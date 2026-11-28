// 列挙の寛容な読み取り。知らない名前・型の違う値でもファイル全体を壊れ扱いにせず、「定義に無い値」として読む。
// 定義に無い値は SettingsValidator.Normalize が欄ごとの既定に戻して警告にする。書き出しは名前の文字列。
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RigSight.Core.Settings;

internal sealed class LenientEnumConverterFactory : JsonConverterFactory
{
    public override bool CanConvert(Type typeToConvert) => typeToConvert.IsEnum;

    public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options) =>
        (JsonConverter)Activator.CreateInstance(typeof(LenientEnumConverter<>).MakeGenericType(typeToConvert))!;
}

internal sealed class LenientEnumConverter<T> : JsonConverter<T> where T : struct, Enum
{
    /// <summary>読めなかった印。どの列挙でも定義に無い値。</summary>
    public static T Unknown { get; } = (T)Enum.ToObject(typeof(T), -1);

    public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.String:
                var text = reader.GetString();
                foreach (var v in Enum.GetValues<T>())
                {
                    if (string.Equals(v.ToString(), text, StringComparison.OrdinalIgnoreCase))
                    {
                        return v;
                    }
                }
                return Unknown;
            case JsonTokenType.Number:
                return reader.TryGetInt32(out var n) ? (T)Enum.ToObject(typeof(T), n) : Unknown;
            default:
                reader.Skip();
                return Unknown;
        }
    }

    public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.ToString());
}
