namespace ACE.Networking.Common.Messages.GameMessages
{
    /// <summary>
    /// The account's subscription is about to run out. The client says nothing until then, and closes with that error when the time is over.<para />
    /// retail: CPlayerSystem::Handle_AwaitingSubscriptionExpiration
    /// </summary>
    public readonly record struct GameMessageAwaitingSubscriptionExpiration(uint SecondsRemaining) : IGameMessage<GameMessageAwaitingSubscriptionExpiration>
    {
        public static GameMessageOpcode Opcode => GameMessageOpcode.AwaitingSubscriptionExpiration;

        public static GameMessageGroup Queue => GameMessageGroup.UIQueue;

        public void Write(ref MessageWriter writer)
        {
            writer.WriteUInt32(SecondsRemaining);
        }

        public static bool TryRead(ref MessageReader reader, out GameMessageAwaitingSubscriptionExpiration message)
        {
            var secondsRemaining = reader.ReadUInt32();

            message = new GameMessageAwaitingSubscriptionExpiration(secondsRemaining);

            return !reader.Failed;
        }
    }
}
