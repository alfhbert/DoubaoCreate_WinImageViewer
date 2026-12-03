namespace ImageViewer.Services
{
    /// <summary>
    /// 索引切换策略：上一张/下一张，首尾循环。
    /// 与视图解耦，便于单独测试与替换（例如后续改为随机顺序）。
    /// </summary>
    public sealed class NavigationService
    {
        /// <summary>索引归一化：越界时循环到另一端。</summary>
        public int Normalize(int index, int count)
        {
            if (count <= 0)
            {
                return -1;
            }

            if (index < 0)
            {
                return count - 1;
            }

            if (index >= count)
            {
                return 0;
            }

            return index;
        }

        public int Next(int index, int count)
        {
            return Normalize(index + 1, count);
        }

        public int Previous(int index, int count)
        {
            return Normalize(index - 1, count);
        }
    }
}
