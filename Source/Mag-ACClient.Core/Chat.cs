using System;
using System.Threading;

using ACE.Entity.Enum;
using ACE.Networking.Client;
using ACE.Networking.Client.Messages;
using ACE.Networking.Common;
using ACE.Networking.Common.GameAction;
using ACE.Networking.Common.GameEvent;
using ACE.Networking.Common.GameMessages;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// What the character says.
    /// What it hears comes with the rest of the server's messages: pass each to <see cref="ChatMessage.TryRead"/>.<para />
    /// Text goes out as given.
    /// The retail client's slash commands, and what it takes out of typed text before sending it, aren't here yet.
    /// </summary>
    public sealed class Chat
    {
        private readonly ClientSession session;
        private readonly Lock gate = new Lock();

        private ChatRoomList rooms;
        private uint roomRequests;

        internal Chat(ClientSession session)
        {
            this.session = session;
        }

        /// <summary>
        /// The chat rooms the server has given the character.
        /// Every room is 0 until it has.
        /// </summary>
        public ChatRoomList Rooms
        {
            get
            {
                lock (gate)
                    return rooms;
            }
        }

        /// <summary>
        /// Says something aloud.
        /// Text that starts with <c>@</c> or <c>/</c> reaches the server the same way, which is how ACE takes its commands.
        /// </summary>
        public void Say(string text)
        {
            session.SendGameAction(GameActionType.Talk, ChatMessages.Text(text));
        }

        public void Emote(string text)
        {
            session.SendGameAction(GameActionType.Emote, ChatMessages.Text(text));
        }

        public void SoulEmote(string text)
        {
            session.SendGameAction(GameActionType.SoulEmote, ChatMessages.Text(text));
        }

        /// <summary>
        /// Says something to one character, by name.
        /// </summary>
        public void Tell(string targetName, string text)
        {
            session.SendGameAction(GameActionType.Tell, ChatMessages.Tell(text, targetName));
        }

        /// <summary>
        /// Says something to one object, by its ID.
        /// </summary>
        public void Tell(uint targetId, string text)
        {
            session.SendGameAction(GameActionType.TalkDirect, ChatMessages.TalkDirect(text, targetId));
        }

        /// <summary>
        /// Says something on one of the game's own channels, such as the fellowship's or the allegiance's.
        /// </summary>
        public void SendToChannel(Channel channel, string text)
        {
            session.SendGameAction(GameActionType.ChatChannel, ChatMessages.ChatChannel(channel, text));
        }

        /// <summary>
        /// Says something in a chat room, such as General or Trade.
        /// It returns false if the server hasn't given the character a room of that kind.
        /// </summary>
        public bool SendToRoom(ChatType room, string text)
        {
            uint roomId;
            uint contextId;

            lock (gate)
            {
                roomId = rooms.GetRoom(room);
                if (roomId == 0)
                    return false;

                // The retail client numbers its requests from 1.
                contextId = ++roomRequests;
            }

            session.Connection.Send(TurbineChat.WriteRequest(contextId, roomId, text, session.CharacterId, room), GameMessageGroup.LoginQueue);
            return true;
        }

        /// <summary>
        /// Takes the list of rooms when the server sends it.
        /// </summary>
        internal void Process(InboundMessage message)
        {
            if (message.Opcode != (uint)GameMessageOpcode.GameEvent)
                return;

            var data = message.Data.Span;
            if (data.Length < 16 || BitConverter.ToUInt32(data.Slice(12)) != (uint)GameEventType.SetTurbineChatChannels)
                return;

            if (!ChatRoomList.TryParse(data, out var list))
                return;

            lock (gate)
                rooms = list;
        }
    }
}
