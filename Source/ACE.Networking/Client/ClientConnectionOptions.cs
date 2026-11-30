namespace ACE.Networking.Client
{
    /// <summary>
    /// What a <see cref="ClientConnection"/> needs to log in to a server.
    /// </summary>
    public sealed class ClientConnectionOptions
    {
        /// <summary>
        /// The server's host name or IP address.
        /// </summary>
        public required string Host { get; init; }

        /// <summary>
        /// The server's main port.
        /// Its second port is this plus one.
        /// </summary>
        public int Port { get; init; } = 9000;

        public required string Account { get; init; }

        public required string Password { get; init; }

        /// <summary>
        /// The local UDP port to use, or 0 to let the system choose.
        /// </summary>
        public int LocalPort { get; init; }
    }
}
