// ============================================================================
//  OverlayPresets —— 内置遮罩场景预设表
//  配置校验 / 遮罩渲染 / 设置界面 / 托盘菜单共用这一份定义。
//  Resource 为嵌入资源名（build.bat /resource），空字符串 = 纯渐变无图。
// ============================================================================

using System;

public enum OverlayPresetLayout
{
    Standard,   // 标题 + 分割线 + 副标题 + 动态行
    Standby     // 小标题 + 大时钟 + 日期 + 副标题
}

public class OverlayPreset
{
    public string Id;
    public string Name;       // 托盘 / 设置里的场景名
    public string Title;      // 遮罩主标题
    public string Subtitle;   // 副标题
    public string Resource;   // 嵌入资源名；空 = 无背景图
    public OverlayPresetLayout Layout;
    public bool Dot;          // 动态行前带蓝色会话指示点
}

public static class OverlayPresets
{
    public static readonly OverlayPreset[] All = new OverlayPreset[]
    {
        new OverlayPreset
        {
            Id = "away", Name = "暂时离开",
            Title = "暂时离开，稍后回来",
            Subtitle = "远程会话仍在进行，请勿操作本机",
            Resource = "overlay-away.jpg",
            Layout = OverlayPresetLayout.Standard,
        },
        new OverlayPreset
        {
            Id = "remote", Name = "远程协作",
            Title = "远程协作中，请勿触碰或关机",
            Subtitle = "屏幕可能被远程操作，请保持电源与网络连接",
            Resource = "overlay-remote.jpg",
            Layout = OverlayPresetLayout.Standard,
            Dot = true,
        },
        new OverlayPreset
        {
            Id = "task", Name = "本地任务运行",
            Title = "本地任务运行中，请勿关机或断电",
            Subtitle = "长时间任务可能持续数小时",
            Resource = "overlay-task.jpg",
            Layout = OverlayPresetLayout.Standard,
        },
        new OverlayPreset
        {
            Id = "standby", Name = "待机中",
            Title = "待机中",
            Subtitle = "如遇紧急情况请联系机主",
            Resource = "overlay-standby.jpg",
            Layout = OverlayPresetLayout.Standby,
        },
    };

    public static OverlayPreset Find(string id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        foreach (OverlayPreset p in All)
            if (string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase)) return p;
        return null;
    }

    public static bool IsValid(string id) { return Find(id) != null; }
}
