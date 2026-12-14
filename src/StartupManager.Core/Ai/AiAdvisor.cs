using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace StartupManager.Core.Ai;

/// <summary>
/// Calls an OpenAI-compatible, Anthropic, or user-templated endpoint and turns
/// the model's answer into structured startup-item advice. Nothing here touches
/// the UI: callers decide where to show errors.
/// </summary>
public sealed class AiAdvisor
{
    private const int BatchSize = 25;

    private static readonly HttpClient SharedHttpClient = new()
    {
        Timeout = Timeout.InfiniteTimeSpan
    };

    private readonly HttpClient _httpClient;

    public AiAdvisor(HttpClient? httpClient = null)
    {
        _httpClient = httpClient ?? SharedHttpClient;
    }

    public async Task<AiAnalysisResult> AnalyzeAsync(
        AiSettings settings,
        IReadOnlyList<AiStartupItem> items,
        bool english = false,
        CancellationToken cancellationToken = default)
    {
        if (settings is null) return AiAnalysisResult.Fail("AI 设置不存在。");

        settings.Normalize();
        if (!settings.IsReady)
        {
            return AiAnalysisResult.Fail(english
                ? "AI advice is not configured yet."
                : "尚未在设置中配置 AI 建议。");
        }

        if (items.Count == 0)
        {
            return AiAnalysisResult.Ok(Array.Empty<AiAdvice>());
        }

        var allAdvice = new List<AiAdvice>();
        var totalUsage = new AiTokenUsage(0, 0);
        foreach (var batch in items.Chunk(BatchSize))
        {
            var result = await AnalyzeBatchAsync(
                    settings,
                    batch,
                    english,
                    cancellationToken)
                .ConfigureAwait(false);

            if (!result.Success) return result;
            allAdvice.AddRange(result.Advice);
            totalUsage = totalUsage.Add(result.Usage);
        }

        return AiAnalysisResult.Ok(allAdvice, totalUsage);
    }

    public async Task<AiAnalysisResult> AnalyzeStreamingAsync(
        AiSettings settings,
        IReadOnlyList<AiStartupItem> items,
        IProgress<AiStreamUpdate>? progress = null,
        bool english = false,
        CancellationToken cancellationToken = default)
    {
        if (settings is null) return AiAnalysisResult.Fail("AI 设置不存在。");

        settings.Normalize();
        if (!settings.IsReady)
        {
            return AiAnalysisResult.Fail(english
                ? "AI advice is not configured yet."
                : "尚未在设置中配置 AI 建议。");
        }

        if (items.Count == 0)
        {
            return AiAnalysisResult.Ok(Array.Empty<AiAdvice>(), new AiTokenUsage(0, 0));
        }

        var batches = items.Chunk(BatchSize).ToList();
        var allAdvice = new List<AiAdvice>();
        var totalUsage = new AiTokenUsage(0, 0);
        for (var i = 0; i < batches.Count; i++)
        {
            var result = await AnalyzeBatchStreamingAsync(
                    settings,
                    batches[i],
                    i,
                    batches.Count,
                    progress,
                    english,
                    cancellationToken)
                .ConfigureAwait(false);

            if (!result.Success) return result;
            allAdvice.AddRange(result.Advice);
            totalUsage = totalUsage.Add(result.Usage);
        }

        return AiAnalysisResult.Ok(allAdvice, totalUsage);
    }

    private async Task<AiAnalysisResult> AnalyzeBatchStreamingAsync(
        AiSettings settings,
        IReadOnlyList<AiStartupItem> items,
        int batchIndex,
        int batchCount,
        IProgress<AiStreamUpdate>? progress,
        bool english,
        CancellationToken cancellationToken)
    {
        progress?.Report(new AiStreamUpdate
        {
            BatchIndex = batchIndex,
            BatchCount = batchCount
        });

        if (settings.Format == AiApiFormat.Custom)
        {
            var fallback = await AnalyzeBatchAsync(settings, items, english, cancellationToken)
                .ConfigureAwait(false);
            if (fallback.Success)
            {
                progress?.Report(new AiStreamUpdate
                {
                    BatchIndex = batchIndex,
                    BatchCount = batchCount,
                    BatchCompleted = true,
                    Usage = fallback.Usage
                });
            }

            return fallback;
        }

        var (systemPrompt, userPrompt) = AiPrompt.Build(items, english);
        if (!AiProtocol.TryBuildRequest(
                settings,
                systemPrompt,
                userPrompt,
                stream: true,
                out var request,
                out var error))
        {
            return AiAnalysisResult.Fail(error ?? "AI 请求配置无效。");
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(settings.TimeoutSeconds));

        try
        {
            using var message = new HttpRequestMessage(HttpMethod.Post, request!.Endpoint)
            {
                Content = new StringContent(request.Body, Encoding.UTF8, "application/json")
            };

            foreach (var header in request.Headers)
            {
                message.Headers.TryAddWithoutValidation(header.Key, header.Value);
            }

            using var response = await _httpClient
                .SendAsync(message, HttpCompletionOption.ResponseHeadersRead, timeout.Token)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                var responseText = await response.Content
                    .ReadAsStringAsync(timeout.Token)
                    .ConfigureAwait(false);
                return AiAnalysisResult.Fail(DescribeHttpError(response.StatusCode, responseText, english));
            }

            var content = new StringBuilder();
            int? inputTokens = null;
            int? outputTokens = null;
            int? cachedTokens = null;
            var firstDelta = true;

            await using var stream = await response.Content
                .ReadAsStreamAsync(timeout.Token)
                .ConfigureAwait(false);
            using var reader = new StreamReader(stream, Encoding.UTF8);

            while (true)
            {
                var line = await reader.ReadLineAsync(timeout.Token).ConfigureAwait(false);
                if (line is null) break;
                if (line.Length == 0 || !line.StartsWith("data:", StringComparison.Ordinal)) continue;

                var data = line[5..].Trim();
                if (data.Length == 0) continue;
                if (data == "[DONE]") break;

                JsonDocument document;
                try
                {
                    document = JsonDocument.Parse(data);
                }
                catch (JsonException)
                {
                    continue;
                }

                using (document)
                {
                    var root = document.RootElement;
                    var delta = AiProtocol.ExtractStreamDelta(settings, root);
                    if (!string.IsNullOrEmpty(delta))
                    {
                        content.Append(delta);
                        progress?.Report(new AiStreamUpdate
                        {
                            BatchIndex = batchIndex,
                            BatchCount = batchCount,
                            Delta = delta,
                            IsFirstToken = firstDelta
                        });
                        firstDelta = false;
                    }

                    var chunkUsage = AiProtocol.ExtractUsage(settings, root);
                    if (chunkUsage is not null)
                    {
                        if (chunkUsage.InputTokens > 0) inputTokens = chunkUsage.InputTokens;
                        if (chunkUsage.OutputTokens > 0) outputTokens = chunkUsage.OutputTokens;
                        if (chunkUsage.CachedInputTokens > 0) cachedTokens = chunkUsage.CachedInputTokens;
                    }
                }
            }

            var usage = inputTokens is null && outputTokens is null && cachedTokens is null
                ? null
                : new AiTokenUsage(
                    inputTokens ?? 0,
                    outputTokens ?? 0,
                    cachedTokens ?? 0);

            progress?.Report(new AiStreamUpdate
            {
                BatchIndex = batchIndex,
                BatchCount = batchCount,
                BatchCompleted = true,
                Usage = usage
            });

            var contentText = content.ToString();
            if (string.IsNullOrWhiteSpace(contentText))
            {
                return AiAnalysisResult.Fail(english
                    ? "The AI service returned an empty response."
                    : "AI 服务返回了空响应。");
            }

            if (!TryParseAdvice(contentText, items, out var advice, out var parseError))
            {
                return AiAnalysisResult.Fail(parseError ?? (english
                    ? "The AI reply could not be parsed."
                    : "无法解析 AI 返回的建议。"));
            }

            return AiAnalysisResult.Ok(advice, usage);
        }
        catch (OperationCanceledException)
        {
            return AiAnalysisResult.Fail(english
                ? "The AI request timed out or was cancelled."
                : "AI 请求超时或已取消。");
        }
        catch (Exception ex)
        {
            return AiAnalysisResult.Fail(english
                ? $"AI request failed: {ex.Message}"
                : $"AI 请求失败：{ex.Message}");
        }
    }

    private async Task<AiAnalysisResult> AnalyzeBatchAsync(
        AiSettings settings,
        IReadOnlyList<AiStartupItem> items,
        bool english,
        CancellationToken cancellationToken)
    {
        var (systemPrompt, userPrompt) = AiPrompt.Build(items, english);
        if (!AiProtocol.TryBuildRequest(
                settings,
                systemPrompt,
                userPrompt,
                stream: false,
                out var request,
                out var error))
        {
            return AiAnalysisResult.Fail(error ?? "AI 请求配置无效。");
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(settings.TimeoutSeconds));

        try
        {
            using var message = new HttpRequestMessage(HttpMethod.Post, request!.Endpoint)
            {
                Content = new StringContent(request.Body, Encoding.UTF8, "application/json")
            };

            foreach (var header in request.Headers)
            {
                message.Headers.TryAddWithoutValidation(header.Key, header.Value);
            }

            using var response = await _httpClient
                .SendAsync(message, HttpCompletionOption.ResponseHeadersRead, timeout.Token)
                .ConfigureAwait(false);

            var responseText = await response.Content
                .ReadAsStringAsync(timeout.Token)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                return AiAnalysisResult.Fail(DescribeHttpError(response.StatusCode, responseText, english));
            }

            var content = AiProtocol.ExtractResponseText(settings, responseText);
            if (string.IsNullOrWhiteSpace(content))
            {
                return AiAnalysisResult.Fail(english
                    ? "The AI service returned an unexpected response shape."
                    : "AI 服务返回的内容无法识别。");
            }

            if (!TryParseAdvice(content, items, out var advice, out var parseError))
            {
                return AiAnalysisResult.Fail(parseError ?? (english
                    ? "The AI reply could not be parsed."
                    : "无法解析 AI 返回的建议。"));
            }

            return AiAnalysisResult.Ok(advice, AiProtocol.ExtractUsage(settings, responseText));
        }
        catch (OperationCanceledException)
        {
            return AiAnalysisResult.Fail(english
                ? "The AI request timed out or was cancelled."
                : "AI 请求超时或已取消。");
        }
        catch (Exception ex)
        {
            return AiAnalysisResult.Fail(english
                ? $"AI request failed: {ex.Message}"
                : $"AI 请求失败：{ex.Message}");
        }
    }

    private static string DescribeHttpError(HttpStatusCode status, string responseText, bool english)
    {
        var code = (int)status;
        var headline = code switch
        {
            401 or 403 => english
                ? "The API key is invalid or not authorised for this model."
                : "API Key 无效，或当前 Key 没有该模型的权限。",
            404 => english
                ? "The API address or model was not found."
                : "API 地址或模型名称不存在。",
            429 => english
                ? "The AI service is rate limiting requests; try again later."
                : "AI 服务请求过于频繁，请稍后重试。",
            >= 500 => english
                ? "The AI service is temporarily unavailable."
                : "AI 服务暂时不可用。",
            _ => english
                ? $"The AI service returned HTTP {code}."
                : $"AI 服务返回 HTTP {code}。"
        };

        var detail = Truncate(responseText.Trim(), 240);
        return string.IsNullOrWhiteSpace(detail) ? headline : $"{headline} {detail}";
    }

    private static string Truncate(string value, int maxLength)
        => value.Length <= maxLength ? value : value[..maxLength] + "…";

    internal static bool TryParseAdvice(
        string content,
        IReadOnlyList<AiStartupItem> items,
        out List<AiAdvice> advice,
        out string? error)
    {
        advice = new List<AiAdvice>();
        error = null;

        var cleaned = CleanModelText(content);
        try
        {
            using var document = JsonDocument.Parse(cleaned);
            var root = document.RootElement;

            if (!TryFindAdviceArray(root, out var array))
            {
                error = "AI 返回的内容不是启动项建议 JSON。";
                return false;
            }

            var byId = items
                .GroupBy(i => i.Id, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First().Id, StringComparer.OrdinalIgnoreCase);

            foreach (var entry in array.EnumerateArray())
            {
                if (entry.ValueKind != JsonValueKind.Object) continue;

                var id = ReadString(entry, "id") ?? string.Empty;
                if (id.Length == 0 && items.Count == 1)
                {
                    id = items[0].Id;
                }

                if (!byId.TryGetValue(id, out var matchedId)) continue;

                var category = ParseCategory(ReadString(entry, "category"));
                var action = ParseAction(ReadString(entry, "action"));
                var reason = ReadString(entry, "reason") ?? string.Empty;
                advice.Add(new AiAdvice(matchedId, category, action, reason.Trim()));
            }

            if (advice.Count == 0)
            {
                error = "AI 返回的建议中没有可识别的启动项。";
                return false;
            }

            return true;
        }
        catch (JsonException)
        {
            error = "AI 返回的内容不是有效的 JSON。";
            return false;
        }
    }

    private static bool TryFindAdviceArray(JsonElement root, out JsonElement array)
    {
        array = default;
        if (root.ValueKind == JsonValueKind.Array)
        {
            array = root;
            return true;
        }

        if (root.ValueKind != JsonValueKind.Object) return false;

        foreach (var name in new[] { "items", "suggestions", "advice", "results" })
        {
            if (root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Array)
            {
                array = value;
                return true;
            }
        }

        return false;
    }

    private static string CleanModelText(string text)
    {
        var trimmed = text.Trim();
        if (trimmed.StartsWith("```", StringComparison.Ordinal))
        {
            var firstLineEnd = trimmed.IndexOf('\n');
            if (firstLineEnd > 0) trimmed = trimmed[(firstLineEnd + 1)..];
            if (trimmed.EndsWith("```", StringComparison.Ordinal))
            {
                trimmed = trimmed[..^3];
            }
        }

        var start = trimmed.IndexOf('{');
        var arrayStart = trimmed.IndexOf('[');
        if (start < 0 || (arrayStart >= 0 && arrayStart < start)) start = arrayStart;
        if (start < 0) return trimmed;

        var end = Math.Max(trimmed.LastIndexOf('}'), trimmed.LastIndexOf(']'));
        return end > start ? trimmed[start..(end + 1)] : trimmed;
    }

    private static string? ReadString(JsonElement element, string name)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (!string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase)) continue;
            return property.Value.ValueKind == JsonValueKind.String
                ? property.Value.GetString()
                : property.Value.ToString();
        }

        return null;
    }

    private static AiAdviceCategory ParseCategory(string? value)
    {
        var text = (value ?? string.Empty).Trim().ToLowerInvariant().Replace("_", string.Empty).Replace("-", string.Empty);
        return text switch
        {
            "system" or "windows" or "builtin" or "系统" or "系统自带" => AiAdviceCategory.System,
            "thirdparty" or "third" or "third-party" or "第三方" => AiAdviceCategory.ThirdParty,
            "bloat" or "bloatware" or "pup" or "流氓" or "流氓软件" => AiAdviceCategory.Bloat,
            "other" or "unknown" or "其他" => AiAdviceCategory.Other,
            _ => AiAdviceCategory.Unknown
        };
    }

    private static AiAdviceAction ParseAction(string? value)
    {
        var text = (value ?? string.Empty).Trim().ToLowerInvariant();
        return text switch
        {
            "keep" or "keepenabled" or "不能关" or "不能关闭" or "保留" => AiAdviceAction.Keep,
            "optional" or "maydisable" or "按需" or "可选" or "可以关" or "可以关闭" => AiAdviceAction.Optional,
            "disable" or "recommenddisable" or "建议关闭" or "建议禁用" or "禁用" => AiAdviceAction.Disable,
            "review" or "other" or "待确认" or "其他" => AiAdviceAction.Review,
            _ => AiAdviceAction.Review
        };
    }
}
