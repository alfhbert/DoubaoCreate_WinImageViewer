namespace ImageViewer.Models
{
    /// <summary>
    /// 需要跨会话记忆的界面与查看状态（序列化为 JSON）。
    /// </summary>
    public sealed class ViewerState
    {
        /// <summary>窗口位置；负值表示尚未记录（首次启动时由系统居中）。</summary>
        public double WindowLeft { get; set; } = -1;

        public double WindowTop { get; set; } = -1;

        public double WindowWidth { get; set; } = 1180;

        public double WindowHeight { get; set; } = 780;

        public bool WindowMaximized { get; set; }

        /// <summary>图片背景色，"#AARRGGBB"。</summary>
        public string BackgroundColor { get; set; } = "#FF101010";

        public bool ShowThumbnails { get; set; } = true;

        public bool ShowInfoPanel { get; set; }

        public int SlideshowIntervalSeconds { get; set; } = 5;

        public string LastFolder { get; set; }
    }
}
