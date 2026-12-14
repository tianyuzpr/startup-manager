using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace StartupManager.Core.Ai;

internal sealed record AiHttpRequest(
    Uri Endpoint,
    string Body,
    IReadOnlyDictionary<string, string> Headers);

internal static class AiProtocol
{
    private const string AnthropicVersion = "2023-06-01";

    private static readonly JsonSerializerOptions BodyJsonOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static bool TryBuildRequest(
        AiSettings settings,
        string systemPrompt,
        string userPrompt,
        bool stream,
        out AiHttpRequest? request,
        out string? error)
    {
        request = null;
        error = null;

        AiHttpRequest? built;
        try
        {
            built = settings.Format switch
            {
                AiApiFormat.OpenAi => BuildOpenAi(settings, systemPrompt, userPrompt, stream),
                AiApiFormat.Anthropic => BuildAnthropic(settings, systemPrompt, userPrompt, stream),
                AiApiFormat.Custom => BuildCustom(settings, systemPrompt, userPrompt),
                _ => throw new InvalidOperationException("不支持的 AI 调用格式。")
            };
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }

        if (built is null)
        {
            error = settings.Format == AiApiFormat.Custom
                ? "自定义请求模板不是有效的 JSON。请检查调用 API 地址和调用格式设置。"
                : "AI 调用地址无效，请检查设置中的 API 地址。";
            return false;
        }

        request = built;
        return true;
    }

    public static bool IsValidCustomTemplate(string? template, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(template))
        {
            error = "自定义请求模板不能为空。";
            return false;
        }

        var sample = ApplyTemplate(template, "model", "system prompt", "user prompt", "api-key");
        try
        {
            using var _ = JsonDocument.Parse(sample);
            return true;
        }
        catch (JsonException)
        {
            error = "自定义请求模板不是有效的 JSON，请检查占位符和引号。";
            return false;
        }
    }

    public static string? ExtractResponseText(AiSettings settings, string responseText)
    {
        try
        {
            using var document = JsonDocument.Parse(responseText);
            var path = settings.Format switch
            {
                AiApiFormat.OpenAi => "choices[0].message.content",
                AiApiFormat.Anthropic => "content[0].text",
                _ => settings.CustomResponsePath
            };

            if (!TryGetPath(document.RootElement, path, out var value)) return null;
            return value.ValueKind switch
            {
                JsonValueKind.String => value.GetString(),
                JsonValueKind.Array => string.Concat(value.EnumerateArray()
                    .Where(e => e.ValueKind == JsonValueKind.Object
                                && e.TryGetProperty("text", out var text)
                                && text.ValueKind == JsonValueKind.String)
                    .Select(e => e.GetProperty("text").GetString())),
                _ => null
            };
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static string? ExtractStreamDelta(AiSettings settings, JsonElement root)
    {
        if (settings.Format == AiApiFormat.OpenAi)
        {
            return TryGetPath(root, "choices[0].delta.content", out var content)
                   && content.ValueKind == JsonValueKind.String
                ? content.GetString()
                : null;
        }

        if (settings.Format == AiApiFormat.Anthropic)
        {
            if (!root.TryGetProperty("type", out var type)
                || type.ValueKind != JsonValueKind.String
                || type.GetString() != "content_block_delta")
            {
                return null;
            }

            return root.TryGetProperty("delta", out var delta)
                   && delta.ValueKind == JsonValueKind.Object
                   && delta.TryGetProperty("text", out var text)
                   && text.ValueKind == JsonValueKind.String
                ? text.GetString()
                : null;
        }

        return null;
    }

    public static AiTokenUsage? ExtractUsage(AiSettings settings, string responseText)
    {
        try
        {
            using var document = JsonDocument.Parse(responseText);
            return ExtractUsage(settings, document.RootElement);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static AiTokenUsage? ExtractUsage(AiSettings settings, JsonElement root)
    {
        JsonElement usage;
        if (settings.Format == AiApiFormat.OpenAi)
        {
            if (!root.TryGetProperty("usage", out usage) || usage.ValueKind != JsonValueKind.Object)
            {
                return null;
            }
        }
        else if (settings.Format == AiApiFormat.Anthropic)
        {
            if (!root.TryGetProperty("usage", out usage) && root.TryGetProperty("message", out var message))
            {
                if (!message.TryGetProperty("usage", out usage))
                {
                    return null;
                }
            }

            if (usage.ValueKind != JsonValueKind.Object) return null;
        }
        else
        {
            return null;
        }

        var input = ReadInt(usage, "prompt_tokens") ?? ReadInt(usage, "input_tokens") ?? 0;
        var output = ReadInt(usage, "completion_tokens") ?? ReadInt(usage, "output_tokens") ?? 0;
        var cached = ReadInt(usage, "cache_read_input_tokens")
                     ?? (usage.TryGetProperty("prompt_tokens_details", out var details)
                         && details.ValueKind == JsonValueKind.Object
                         ? ReadInt(details, "cached_tokens")
                         : null)
                     ?? 0;

        if (input == 0 && output == 0 && cached == 0) return null;
        return new AiTokenUsage(input, output, cached);
    }

    private static int? ReadInt(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var value)) return null;
        return value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number)
            ? number
            : null;
    }

    private static AiHttpRequest? BuildOpenAi(
        AiSettings settings,
        string systemPrompt,
        string userPrompt,
        bool stream)
    {
        if (!TryBuildUri(settings.BaseUrl, "/chat/completions", out var endpoint))
        {
            return null;
        }

        object body = stream
            ? new
            {
                model = settings.Model,
                messages = new object[]
                {
                    new { role = "system", content = systemPrompt },
                    new { role = "user", content = userPrompt }
                },
                stream = true,
                stream_options = new { include_usage = true }
            }
            : new
            {
                model = settings.Model,
                messages = new object[]
                {
                    new { role = "system", content = systemPrompt },
                    new { role = "user", content = userPrompt }
                },
                stream = false
            };

        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(settings.ApiKey))
        {
            headers["Authorization"] = "Bearer " + settings.ApiKey.Trim();
        }

        return new AiHttpRequest(
            endpoint!,
            JsonSerializer.Serialize(body, BodyJsonOptions),
            headers);
    }

    private static AiHttpRequest? BuildAnthropic(
        AiSettings settings,
        string systemPrompt,
        string userPrompt,
        bool stream)
    {
        if (!TryBuildUri(settings.BaseUrl, "/messages", out var endpoint))
        {
            return null;
        }

        object body = stream
            ? new
            {
                model = settings.Model,
                max_tokens = 2000,
                system = systemPrompt,
                messages = new[]
                {
                    new { role = "user", content = userPrompt }
                },
                stream = true
            }
            : new
            {
                model = settings.Model,
                max_tokens = 2000,
                system = systemPrompt,
                messages = new[]
                {
                    new { role = "user", content = userPrompt }
                }
            };

        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["anthropic-version"] = AnthropicVersion
        };

        if (!string.IsNullOrWhiteSpace(settings.ApiKey))
        {
            headers["x-api-key"] = settings.ApiKey.Trim();
        }

        return new AiHttpRequest(
            endpoint!,
            JsonSerializer.Serialize(body, BodyJsonOptions),
            headers);
    }

    private static AiHttpRequest? BuildCustom(AiSettings settings, string systemPrompt, string userPrompt)
    {
        if (!TryBuildUri(settings.BaseUrl, string.Empty, out var endpoint))
        {
            return null;
        }

        if (!IsValidCustomTemplate(settings.CustomRequestTemplate, out _))
        {
            return null;
        }

        var body = ApplyTemplate(
            settings.CustomRequestTemplate,
            settings.Model,
            systemPrompt,
            userPrompt,
            settings.ApiKey);

        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(settings.ApiKey)
            && !string.IsNullOrWhiteSpace(settings.CustomAuthHeader))
        {
            headers[settings.CustomAuthHeader.Trim()] =
                (settings.CustomAuthPrefix ?? string.Empty) + settings.ApiKey.Trim();
        }

        return new AiHttpRequest(endpoint!, body, headers);
    }

    private static bool TryBuildUri(string baseUrl, string suffix, out Uri? uri)
    {
        uri = null;
        var text = baseUrl?.Trim() ?? string.Empty;
        if (text.Length == 0) return false;

        if (suffix.Length > 0 && !text.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
        {
            text = text.TrimEnd('/') + suffix;
        }

        if (!Uri.TryCreate(text, UriKind.Absolute, out var parsed)) return false;
        if (parsed.Scheme is not ("http" or "https")) return false;

        uri = parsed;
        return true;
    }

    private static string ApplyTemplate(
        string template,
        string model,
        string systemPrompt,
        string userPrompt,
        string apiKey)
    {
        // Placeholders sit inside JSON string literals in the default template,
        // so the values are escaped but the surrounding quotes stay intact.
        return template
            .Replace("{{model}}", JsonEscape(model), StringComparison.Ordinal)
            .Replace("{{system}}", JsonEscape(systemPrompt), StringComparison.Ordinal)
            .Replace("{{prompt}}", JsonEscape(userPrompt), StringComparison.Ordinal)
            .Replace("{{apiKey}}", JsonEscape(apiKey), StringComparison.Ordinal);
    }

    private static string JsonEscape(string? value)
    {
        var json = JsonSerializer.Serialize(value ?? string.Empty, BodyJsonOptions);
        return json.Length >= 2 ? json[1..^1] : string.Empty;
    }

    private static bool TryGetPath(JsonElement root, string? path, out JsonElement value)
    {
        value = root;
        if (string.IsNullOrWhiteSpace(path)) return false;

        var index = 0;
        while (index < path.Length)
        {
            if (path[index] == '.')
            {
                index++;
                continue;
            }

            if (path[index] == '[')
            {
                var close = path.IndexOf(']', index);
                if (close < 0) return false;
                var number = path[(index + 1)..close].Trim();
                if (!int.TryParse(number, out var arrayIndex)) return false;
                if (value.ValueKind != JsonValueKind.Array || arrayIndex < 0 || arrayIndex >= value.GetArrayLength())
                {
                    return false;
                }

                value = value.EnumerateArray().ElementAt(arrayIndex);
                index = close + 1;
                continue;
            }

            var end = index;
            while (end < path.Length && path[end] != '.' && path[end] != '[') end++;
            var name = path[index..end];
            if (value.ValueKind != JsonValueKind.Object || !value.TryGetProperty(name, out var child))
            {
                return false;
            }

            value = child;
            index = end;
        }

        return true;
    }
}

internal static class AiPrompt
{
    public static (string System, string User) Build(
        IReadOnlyList<AiStartupItem> items,
        bool english,
        string? extraContext = null)
    {
        var system = english
            ? """
              You are the startup-item advisor inside Qihang, a startup manager.
              Classify every item below into exactly one category and recommend exactly one action.

              Rules:
              1. system: Windows/OS built-in components, drivers, critical services, security or update components -> action keep. Never recommend disabling these.
              2. thirdParty: ordinary third-party applications. They can be disabled when needed for performance, so action optional; mention the tradeoff in the reason.
              3. bloat: adware, bundleware, trialware, telemetry/marketing helpers, or unwanted software with aggressive startup behaviour -> action disable.
              4. other: unclear, unknown, or insufficient evidence -> action review.
              Do not recommend disabling security software, antivirus, drivers, system update services, or protected items.
              Return JSON only, with no markdown fence and no prose:
              {"items":[{"id":"the input id","category":"system|thirdParty|bloat|other","action":"keep|optional|disable|review","reason":"one concise sentence"}]}
              Keep every id exactly as supplied. Give one entry per input item.
              """
            : """
              你是「启航」启动项管理器中的分析助手。请把下面每个启动项归入一个类别，并给出一个明确建议。

              规则：
              1. system（系统或 Windows 自带）：系统组件、驱动、关键服务、安全或更新组件 -> action 为 keep，绝不能建议关闭。
              2. thirdParty（第三方软件）：普通第三方应用，如果考虑性能可以关闭 -> action 为 optional，并在理由中说明影响。
              3. bloat（流氓软件）：广告软件、捆绑软件、试用软件、遥测/推广组件，或行为激进的非必要程序 -> action 为 disable，建议关闭。
              4. other（其他）：信息不足、无法判断或不属于以上三类 -> action 为 review。
              不要建议关闭安全软件、杀毒软件、驱动、系统更新服务或受保护项目。
              只输出 JSON，不要 Markdown 代码块，不要额外说明：
              {"items":[{"id":"输入中的 id","category":"system|thirdParty|bloat|other","action":"keep|optional|disable|review","reason":"一句简洁的理由"}]}
              每个输入项都必须有一个结果，id 必须与输入完全一致。
              """;

        var payload = JsonSerializer.Serialize(items, BodyJsonOptions);
        var user = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(extraContext))
        {
            user.AppendLine(extraContext.Trim());
            user.AppendLine();
        }

        user.AppendLine(english ? "Startup items (JSON):" : "启动项（JSON）：");
        user.Append(payload);
        return (system, user.ToString());
    }

    private static readonly JsonSerializerOptions BodyJsonOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };
}
