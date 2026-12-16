using System.Text.Json;
using System.Text.Json.Serialization;

namespace StockPrototype.Core;

/// <summary>定义项目 JSON 的字段与时间格式，并读取随程序集打包的 JSON。</summary>
internal static class ConfigurationJson
{
    private const string GameResourceName = "StockPrototype.game.json";
    /// <summary>人类功能配置在程序集中的资源名，供启动加载和独立测试共用。</summary>
    internal const string HumanResourceName = "StockPrototype.human.json";
    /// <summary>人生模拟配置在应用及独立工具中的资源名。</summary>
    internal const string LifeResourceName = "StockPrototype.life.json";

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        Converters = { new SecondsConverter(), new JsonStringEnumConverter(allowIntegerValues: false) }
    };

    /// <summary>读取随程序集打包的 JSON，供导出版本及独立测试使用。</summary>
    /// <param name="resourceName">程序集内的资源名称，省略时读取游戏配置。</param>
    /// <returns>资源的完整 JSON 文本。</returns>
    public static string ReadBundled(string resourceName = GameResourceName)
    {
        using var stream = typeof(ConfigurationJson).Assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidDataException($"Missing embedded JSON resource: {resourceName}");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    /// <summary>按项目约定将 JSON 根对象或其中的区段反序列化为强类型设置。</summary>
    /// <typeparam name="T">要创建的配置类型。</typeparam>
    /// <param name="section">配置区段对应的 JSON 元素。</param>
    /// <returns>反序列化后的配置对象。</returns>
    /// <exception cref="JsonException">区段为空，或缺少必填字段，或字段类型不正确。</exception>
    public static T Read<T>(JsonElement section) where T : class =>
        section.Deserialize<T>(Options) ?? throw new JsonException($"Missing configuration section for {typeof(T).Name}.");

    /// <summary>把 JSON 数值秒转换为 .NET 持续时间。</summary>
    private sealed class SecondsConverter : JsonConverter<TimeSpan>
    {
        /// <summary>读取以秒计的数值，保留小数秒。</summary>
        /// <param name="reader">当前位于持续时间的 JSON 读取器。</param>
        /// <param name="typeToConvert">目标类型 <see cref="TimeSpan"/>。</param>
        /// <param name="options">其余字段使用的序列化设置。</param>
        /// <returns>数值对应的持续时间。</returns>
        public override TimeSpan Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            TimeSpan.FromSeconds(reader.GetDouble());

        /// <summary>以数值形式写入秒数。</summary>
        /// <param name="writer">接收数值的 JSON 写入器。</param>
        /// <param name="value">要写入的持续时间。</param>
        /// <param name="options">其余字段使用的序列化设置。</param>
        public override void Write(Utf8JsonWriter writer, TimeSpan value, JsonSerializerOptions options) =>
            writer.WriteNumberValue(value.TotalSeconds);
    }
}
