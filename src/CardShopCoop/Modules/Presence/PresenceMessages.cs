using System;
using System.Collections.Generic;
using CardShopCoop.Net;
using CardShopCoop.Net.Protocol;
using CardShopCoop.Modules.Catalog;
using CardShopCoop.Api;
using Newtonsoft.Json;
using UnityEngine;

namespace CardShopCoop.Modules.Presence
{
    /// <summary>Host roster. <see cref="PresenceRosterEntry.Id"/> values are the host's canonical
    /// player ids for the session; they are payload identity, never a transport handle.</summary>
    [NetworkMessage]
    public sealed class PresenceRosterMessage : INetMessage
    {
        // Host-provided identity. This is deliberately not inferred from a client payload or a
        // transport-local id; it lets the module stand alone after CoopCore is cut over.
        public int SelfId;
        public readonly List<PresenceRosterEntry> Entries = new();
    }

    public sealed class PresenceRosterEntry
    {
        public int Id;
        public string Name;
        public ulong SteamId;
    }

    public enum PresenceEntityDeltaKind : byte
    {
        Add = 1,
        Update = 2,
        Remove = 3,
    }

    [NetworkMessage]
    public sealed class PresenceRosterDeltaMessage : INetMessage
    {
        public PresenceEntityDeltaKind Kind;
        public int Id;
        public PresenceRosterEntry Entry;
    }

    /// <summary>Client-to-host appearance intent. The host never trusts a client id from a
    /// payload; the authenticated sender supplies identity. The client has already applied the
    /// model locally, so this is a prediction: <see cref="OnUndo"/> restores the previous local
    /// appearance and <see cref="OnMerge"/> applies the host's authoritative answer.</summary>
    [NetworkMessage]
    public sealed class PresenceModelRequestMessage : ActionMessage
    {
        public bool Female;
        public int ModelIndex;
        public string CustomizationJson;

        /// <summary>The locally applied model before this change. Local undo state; never
        /// serialized.</summary>
        [NonSerialized]
        public PresenceModelEntry Previous;

        public override void OnUndo(ActionResponseMessage response)
            => PresenceClientBehaviour.Active?.UndoModel(this);

        public override void OnMerge(ActionResponseMessage response)
            => PresenceClientBehaviour.Active?.MergeModel(this, response);
    }

    /// <summary>The host's authoritative appearance for the requesting player after one model
    /// intent. Sent to the actor only; peers learn the same state through
    /// <see cref="PresenceModelDeltaMessage"/>.</summary>
    [NetworkMessage]
    public sealed class PresenceModelResponseMessage : ActionResponseMessage
    {
        /// <summary>The host's stored appearance for the actor, or null when the host has none.</summary>
        public PresenceModelEntry Entry;
    }

    /// <summary>Authoritative appearance state. Entry 0 is the host; other ids are the host's
    /// canonical player ids, never ids supplied by a client.</summary>
    [NetworkMessage]
    public sealed class PresenceModelStateMessage : INetMessage
    {
        public readonly List<PresenceModelEntry> Entries = new();
    }

    public sealed class PresenceModelEntry
    {
        public int Id;
        public bool Female;
        public int ModelIndex;
        public string CustomizationJson;
    }

    /// <summary>Host-to-peer authoritative appearance change. The actor itself is settled by
    /// <see cref="PresenceModelResponseMessage"/>, so this is only relayed to the other peers.</summary>
    [NetworkMessage]
    public sealed class PresenceModelDeltaMessage : INetMessage
    {
        public PresenceEntityDeltaKind Kind;
        public int Id;
        public PresenceModelEntry Entry;
    }

    /// <summary>Latest local transform sample. This is the 15 Hz unreliable stream, so it carries
    /// only fixed-size data; the discrete hold appearance (item types / card faces) travels in
    /// <see cref="PresenceHoldMessage"/> on the reliable lane. Its JSON converter is attached to
    /// the module DTO rather than the shared wire settings, so this feature can be cut over
    /// without teaching the legacy namespace about a second state type.</summary>
    [NetworkMessage(Reliability = Reliability.Transient)]
    [JsonConverter(typeof(PresenceStateJsonConverter))]
    public sealed class PresenceStateMessage : INetMessage
    {
        public Vector3 Position;
        public float Yaw;
        public Vector3 CameraPosition;
        public Quaternion CameraRotation;
        public float Speed;
        /// <summary>Whether the local player is crouched. Crouch is a visual stance only; the
        /// game itself lowers the camera and halves movement speed, so this rides the continuous
        /// state stream and self-heals after a dropped transient sample.</summary>
        public bool Crouching;
    }

    /// <summary>Host relay of a state sample. SenderId is the host's canonical player id, written
    /// from the authenticated sender and never accepted from the original client.</summary>
    [NetworkMessage(Reliability = Reliability.Transient)]
    public sealed class PresenceRelayStateMessage : INetMessage
    {
        public int SenderId;
        public PresenceStateMessage State = new();
    }

    /// <summary>Discrete hold appearance: the hold pose byte plus the carried item types or card
    /// faces. This is sent reliably and only when it changes; the verbose CardData list does not
    /// fit the unreliable MTU once a hand fills up, so it must never ride the 15 Hz stream.</summary>
    [NetworkMessage]
    [JsonConverter(typeof(PresenceHoldJsonConverter))]
    public sealed class PresenceHoldMessage : INetMessage
    {
        public byte Hold;
        public List<int> HoldTypes;
        public List<CardData> HoldCards;
    }

    /// <summary>Host relay of a peer's hold appearance. SenderId is the host's canonical player
    /// id, written from the authenticated sender and never accepted from the original client.</summary>
    [NetworkMessage]
    public sealed class PresenceRelayHoldMessage : INetMessage
    {
        public int SenderId;
        public PresenceHoldMessage Hold = new();
    }

    [NetworkMessage]
    public sealed class PresenceEmoteMessage : INetMessage
    {
        public byte Emote;
    }

    [NetworkMessage]
    public sealed class PresenceActivityMessage : INetMessage
    {
        public byte Activity;
        public EItemType Pack;
    }

    /// <summary>Host-to-client visual event. SenderId is authoritative and uses the same
    /// canonical player id space as PresenceRelayStateMessage.</summary>
    [NetworkMessage]
    public sealed class PresenceRelayTagMessage : INetMessage
    {
        public int SenderId;
        public byte Kind;
        public EItemType Extra;
    }

    /// <summary>Module-local copy of the legacy PlayerState converter. Item ids are translated
    /// by name at the wire edge, and vectors/quaternions retain their
    /// compact array shape from the existing protocol.</summary>
    internal sealed class PresenceStateJsonConverter : JsonConverter
    {
        public override bool CanConvert(Type objectType)
        {
            return objectType == typeof(PresenceStateMessage);
        }

        public override void WriteJson(JsonWriter writer, object value, JsonSerializer serializer)
        {
            var message = (PresenceStateMessage)value;
            writer.WriteStartObject();
            writer.WritePropertyName("Position");
            serializer.Serialize(writer, message.Position);
            writer.WritePropertyName("Yaw");
            writer.WriteValue(message.Yaw);
            writer.WritePropertyName("CameraPosition");
            serializer.Serialize(writer, message.CameraPosition);
            writer.WritePropertyName("CameraRotation");
            serializer.Serialize(writer, message.CameraRotation);
            writer.WritePropertyName("Speed");
            writer.WriteValue(message.Speed);
            writer.WritePropertyName("Crouching");
            writer.WriteValue(message.Crouching);
            writer.WriteEndObject();
        }

        public override object ReadJson(JsonReader reader, Type objectType, object existingValue,
            JsonSerializer serializer)
        {
            if (reader.TokenType != JsonToken.StartObject)
            {
                throw new JsonSerializationException("PresenceState must be an object");
            }

            var message = new PresenceStateMessage();
            while (reader.Read() && reader.TokenType != JsonToken.EndObject)
            {
                if (reader.TokenType != JsonToken.PropertyName)
                {
                    throw new JsonSerializationException("Invalid PresenceState property");
                }

                var name = (string)reader.Value;
                if (!reader.Read())
                {
                    throw new JsonSerializationException("Unexpected end of PresenceState");
                }

                switch (name)
                {
                    case "Position":
                        message.Position = serializer.Deserialize<Vector3>(reader);
                        break;
                    case "Yaw":
                        message.Yaw = serializer.Deserialize<float>(reader);
                        break;
                    case "CameraPosition":
                        message.CameraPosition = serializer.Deserialize<Vector3>(reader);
                        break;
                    case "CameraRotation":
                        message.CameraRotation = serializer.Deserialize<Quaternion>(reader);
                        break;
                    case "Speed":
                        message.Speed = serializer.Deserialize<float>(reader);
                        break;
                    case "Crouching":
                        message.Crouching = serializer.Deserialize<bool>(reader);
                        break;
                    default:
                        reader.Skip();
                        break;
                }
            }

            return message;
        }

    }

    /// <summary>Serializes the discrete hold appearance. HoldTypes uses the shared item wire names
    /// and HoldCards goes through the shared enum converters, so a peer on another game build or
    /// with a different modded-card set still resolves the same identities.</summary>
    internal sealed class PresenceHoldJsonConverter : JsonConverter
    {
        public override bool CanConvert(Type objectType)
        {
            return objectType == typeof(PresenceHoldMessage);
        }

        public override void WriteJson(JsonWriter writer, object value, JsonSerializer serializer)
        {
            var message = (PresenceHoldMessage)value;
            writer.WriteStartObject();
            writer.WritePropertyName("Hold");
            writer.WriteValue(message.Hold);
            writer.WritePropertyName("HoldTypes");
            writer.WriteStartArray();
            if (message.HoldTypes != null)
            {
                foreach (var id in message.HoldTypes)
                {
                    writer.WriteValue(CatalogIdMap.ToHostValue(EnumKind.ItemType, id));
                }
            }

            writer.WriteEndArray();
            writer.WritePropertyName("HoldCards");
            serializer.Serialize(writer, message.HoldCards);
            writer.WriteEndObject();
        }

        public override object ReadJson(JsonReader reader, Type objectType, object existingValue,
            JsonSerializer serializer)
        {
            if (reader.TokenType != JsonToken.StartObject)
            {
                throw new JsonSerializationException("PresenceHold must be an object");
            }

            var message = new PresenceHoldMessage();
            while (reader.Read() && reader.TokenType != JsonToken.EndObject)
            {
                if (reader.TokenType != JsonToken.PropertyName)
                {
                    throw new JsonSerializationException("Invalid PresenceHold property");
                }

                var name = (string)reader.Value;
                if (!reader.Read())
                {
                    throw new JsonSerializationException("Unexpected end of PresenceHold");
                }

                switch (name)
                {
                    case "Hold":
                        message.Hold = serializer.Deserialize<byte>(reader);
                        break;
                    case "HoldTypes":
                        ReadHoldTypes(reader, message);
                        break;
                    case "HoldCards":
                        ReadHoldCards(reader, serializer, message);
                        break;
                    default:
                        reader.Skip();
                        break;
                }
            }

            return message;
        }

        private static void ReadHoldTypes(JsonReader reader, PresenceHoldMessage message)
        {
            if (reader.TokenType == JsonToken.Null)
            {
                return;
            }

            if (reader.TokenType != JsonToken.StartArray)
            {
                throw new JsonSerializationException("Presence HoldTypes must be an array");
            }

            message.HoldTypes = new List<int>();
            while (reader.Read() && reader.TokenType != JsonToken.EndArray)
            {
                var hostValue = Convert.ToInt32(reader.Value,
                    System.Globalization.CultureInfo.InvariantCulture);
                message.HoldTypes.Add(CatalogIdMap.FromHostValue(EnumKind.ItemType, hostValue));
            }
        }

        private static void ReadHoldCards(JsonReader reader, JsonSerializer serializer,
            PresenceHoldMessage message)
        {
            if (reader.TokenType == JsonToken.Null)
            {
                return;
            }

            if (reader.TokenType != JsonToken.StartArray)
            {
                throw new JsonSerializationException("Presence HoldCards must be an array");
            }

            message.HoldCards = new List<CardData>();
            while (reader.Read() && reader.TokenType != JsonToken.EndArray)
            {
                message.HoldCards.Add(serializer.Deserialize<CardData>(reader));
            }
        }
    }
}
