using System.Text.Json;
using System.Text.Json.Serialization;

namespace PanoramicData.NugetManagement.Web.Services;

/// <summary>The object dictionary converter members of <see cref="DashboardCacheService"/>.</summary>
public partial class DashboardCacheService
{
	/// <summary>
	/// Handles <see cref="Dictionary{TKey, TValue}"/> where TValue is <see cref="object"/>
	/// by reading JSON values as their natural types (string, string[], etc.).
	/// </summary>
	private sealed class ObjectDictionaryConverter : JsonConverter<Dictionary<string, object>>
	{
		public override Dictionary<string, object>? Read(
			ref Utf8JsonReader reader,
			Type typeToConvert,
			JsonSerializerOptions options)
		{
			_ = typeToConvert;
			_ = options;

			if (reader.TokenType != JsonTokenType.StartObject)
			{
				throw new JsonException();
			}

			return ReadObject(ref reader);
		}

		public override void Write(
			Utf8JsonWriter writer,
			Dictionary<string, object> value,
			JsonSerializerOptions options)
		{
			writer.WriteStartObject();

			foreach (var (key, val) in value)
			{
				writer.WritePropertyName(key);
				WriteValue(writer, val);
			}

			writer.WriteEndObject();
		}

		private static object ReadValue(ref Utf8JsonReader reader) => reader.TokenType switch
		{
			JsonTokenType.String => reader.GetString()!,
			JsonTokenType.Number => reader.GetDouble(),
			JsonTokenType.True => true,
			JsonTokenType.False => false,
			JsonTokenType.Null => null!,
			JsonTokenType.StartArray => ReadArray(ref reader),
			JsonTokenType.StartObject => ReadObject(ref reader),
			_ => throw new JsonException($"Unexpected token {reader.TokenType}")
		};

		private static string[] ReadArray(ref Utf8JsonReader reader)
		{
			var list = new List<string>();
			while (reader.Read())
			{
				if (reader.TokenType == JsonTokenType.EndArray)
				{
					return [.. list];
				}

				if (reader.TokenType == JsonTokenType.String)
				{
					list.Add(reader.GetString()!);
				}
				else
				{
					// For non-string array elements, convert to string representation
					using var doc = JsonDocument.ParseValue(ref reader);
					list.Add(doc.RootElement.ToString());
				}
			}

			return [.. list];
		}

		private static Dictionary<string, object> ReadObject(ref Utf8JsonReader reader)
		{
			var dict = new Dictionary<string, object>();
			while (reader.Read())
			{
				if (reader.TokenType == JsonTokenType.EndObject)
				{
					return dict;
				}

				var key = reader.GetString()!;
				reader.Read();
				dict[key] = ReadValue(ref reader);
			}

			return dict;
		}

		private static void WriteValue(Utf8JsonWriter writer, object? val)
		{
			if (TryWriteScalar(writer, val))
			{
				return;
			}

			switch (val)
			{
				case string[] arr:
					writer.WriteStartArray();
					foreach (var item in arr)
					{
						writer.WriteStringValue(item);
					}

					writer.WriteEndArray();
					break;
				case object[] arr:
					writer.WriteStartArray();
					foreach (var item in arr)
					{
						WriteValue(writer, item);
					}

					writer.WriteEndArray();
					break;
				case Dictionary<string, object> dict:
					writer.WriteStartObject();
					foreach (var (k, v) in dict)
					{
						writer.WritePropertyName(k);
						WriteValue(writer, v);
					}

					writer.WriteEndObject();
					break;
				case Dictionary<string, string> strings:
					writer.WriteStartObject();
					foreach (var (k, v) in strings)
					{
						writer.WriteString(k, v);
					}

					writer.WriteEndObject();
					break;
				default:
					writer.WriteStringValue(val?.ToString());
					break;
			}
		}

		private static bool TryWriteScalar(Utf8JsonWriter writer, object? val)
		{
			switch (val)
			{
				case null:
					writer.WriteNullValue();
					return true;
				case string s:
					writer.WriteStringValue(s);
					return true;
				case bool b:
					writer.WriteBooleanValue(b);
					return true;
				case int i:
					writer.WriteNumberValue(i);
					return true;
				case long l:
					writer.WriteNumberValue(l);
					return true;
				case double d:
					writer.WriteNumberValue(d);
					return true;
				default:
					return false;
			}
		}
	}
}
