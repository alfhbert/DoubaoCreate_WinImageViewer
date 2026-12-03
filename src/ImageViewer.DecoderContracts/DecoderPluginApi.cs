namespace ImageViewer.Decoding
{
    /// <summary>
    /// 解码器插件契约的版本声明。
    /// 主程序只接受 <see cref="DecoderInfo.ApiVersion"/> 与本版本一致的插件；
    /// 契约（接口/数据结构）一旦变更即递增此常量，避免旧插件在运行时出现不可预期的行为。
    /// </summary>
    public static class DecoderPluginApi
    {
        /// <summary>当前契约版本。</summary>
        public const int CurrentVersion = 1;

        /// <summary>插件必须引用的契约程序集名。</summary>
        public const string ContractAssemblyName = "ImageViewer.DecoderContracts";
    }
}
