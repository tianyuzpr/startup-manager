using StartupManager.Core.Ai;
using StartupManager.Localization;

namespace StartupManager.Services;

public static class AiAdviceText
{
    public static string Category(AiAdviceCategory category) => category switch
    {
        AiAdviceCategory.System => L.T("系统或 Windows 自带"),
        AiAdviceCategory.ThirdParty => L.T("第三方软件"),
        AiAdviceCategory.Bloat => L.T("流氓软件"),
        AiAdviceCategory.Other => L.T("其他"),
        _ => L.T("未知")
    };

    public static string Action(AiAdviceAction action) => action switch
    {
        AiAdviceAction.Keep => L.T("不能关闭"),
        AiAdviceAction.Optional => L.T("性能需要时可关闭"),
        AiAdviceAction.Disable => L.T("建议关闭"),
        AiAdviceAction.Review => L.T("建议人工确认"),
        _ => L.T("建议人工确认")
    };
}
