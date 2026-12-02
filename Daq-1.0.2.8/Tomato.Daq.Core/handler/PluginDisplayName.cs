namespace Tomato.Daq.Core.handler
{
    /// <summary>
    /// 插件名展示工具：将底层框架的 "Snet." 前缀从插件名中隐藏，仅用于界面展示。
    /// 不影响插件加载——功能键（Name/PackName/DeviceType）仍保留原始值，反射实例化依赖原始名。
    /// </summary>
    public static class PluginDisplayName
    {
        private const string Prefix = "Snet.";

        /// <summary>
        /// 去掉 "Snet." 前缀，得到面向用户的显示名（如 "Snet.Modbus" → "Modbus"）。
        /// 非 Snet 前缀的名称原样返回。
        /// </summary>
        /// <param name="name">原始插件名</param>
        /// <returns>展示名</returns>
        public static string Hide(string? name)
        {
            if (string.IsNullOrEmpty(name))
                return name ?? string.Empty;

            return name.StartsWith(Prefix, System.StringComparison.OrdinalIgnoreCase)
                ? name[Prefix.Length..]
                : name;
        }
    }
}
