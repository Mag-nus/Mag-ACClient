namespace ACE.Networking.Client
{
    /// <summary>
    /// Counters and gauges for one connection, read at one moment.
    /// </summary>
    public readonly record struct ClientConnectionStatistics(
        long DatagramsSent,
        long DatagramsReceived,
        long DatagramsDropped,
        long PacketsResent,
        int UnacknowledgedPackets,
        int PartialMessages,
        float? RoundTripTime);
}
