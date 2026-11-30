using System;
using System.Globalization;
using CardShopCoop.Api;
using CardShopCoop.Modules.Presence;
using Newtonsoft.Json;

namespace CardShopCoop.Net
{
    /// <summary>
    /// A DTO may carry a <see cref="PlayerRef"/> to name a session player. The wire carries the
    /// host-canonical id and the sender's name snapshot; the receiver derives IsHost from id 0 and
    /// IsSelf from its own role/id. No roster lookup is required, so a reference works even before
    /// the local roster has synced.
    /// </summary>
    internal sealed class PlayerRefJsonConverter : JsonConverter
    {
        public override bool CanConvert(Type type) => type == typeof(PlayerRef);

        public override void WriteJson(JsonWriter writer, object value, JsonSerializer serializer)
        {
            if (value is not PlayerRef player)
            {
                writer.WriteNull();
                return;
            }

            writer.WriteStartObject();
            writer.WritePropertyName("id");
            writer.WriteValue(player.Id);
            if (!string.IsNullOrEmpty(player.Name))
            {
                writer.WritePropertyName("name");
                writer.WriteValue(player.Name);
            }
            writer.WriteEndObject();
        }

        public override object ReadJson(JsonReader reader, Type objectType, object existingValue,
            JsonSerializer serializer)
        {
            if (reader.TokenType == JsonToken.Null)
            {
                return null;
            }

            if (reader.TokenType != JsonToken.StartObject)
            {
                throw new JsonSerializationException("PlayerRef must be a JSON object.");
            }

            var hasId = false;
            var id = -1;
            string name = null;

            while (reader.Read() && reader.TokenType != JsonToken.EndObject)
            {
                if (reader.TokenType != JsonToken.PropertyName)
                {
                    throw new JsonSerializationException("Invalid PlayerRef property.");
                }

                var property = (string)reader.Value;
                if (!reader.Read())
                {
                    throw new JsonSerializationException("Unexpected end of PlayerRef.");
                }

                switch (property)
                {
                    case "id":
                        if (reader.TokenType != JsonToken.Integer || reader.Value == null)
                        {
                            throw new JsonSerializationException(
                                "PlayerRef id must be an integer.");
                        }

                        try
                        {
                            id = Convert.ToInt32(reader.Value, CultureInfo.InvariantCulture);
                        }
                        catch (Exception error) when (error is OverflowException
                            or FormatException or InvalidCastException)
                        {
                            throw new JsonSerializationException(
                                "PlayerRef id is out of range.", error);
                        }

                        hasId = true;
                        break;
                    case "name":
                        if (reader.TokenType == JsonToken.Null)
                        {
                            name = null;
                        }
                        else if (reader.TokenType == JsonToken.String)
                        {
                            name = (string)reader.Value;
                        }
                        else
                        {
                            throw new JsonSerializationException(
                                "PlayerRef name must be a string or null.");
                        }
                        break;
                    default:
                        reader.Skip();
                        break;
                }
            }

            if (!hasId)
            {
                throw new JsonSerializationException("PlayerRef has no player id.");
            }

            if (id < 0)
            {
                return null;
            }

            return PresenceApi.GetOrCreateWirePlayerRef(id, name);
        }
    }
}
