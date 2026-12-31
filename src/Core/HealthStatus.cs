namespace WhaleDiskWatch.Core
{
    /// <summary>
    /// 四档健康状态。Unknown 表示数据缺失或接口不支持，不能解释为正常。
    /// </summary>
    public enum HealthStatus
    {
        /// <summary>正常。</summary>
        Normal = 0,

        /// <summary>注意。</summary>
        Attention = 1,

        /// <summary>警告。</summary>
        Warning = 2,

        /// <summary>无法判定。</summary>
        Unknown = 3
    }
}
