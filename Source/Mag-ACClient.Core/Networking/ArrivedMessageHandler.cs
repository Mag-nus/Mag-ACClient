namespace Mag_ACClient.Core.Networking
{
    /// <summary>
    /// Takes a message from the server on the thread that received it, one at a time and in order.<para />
    /// The connection is locked meanwhile.
    /// The handler can send, but nothing else of the connection moves until it returns, so it mustn't wait for anything that takes long, nor for
    /// another thread that may be sending.
    /// </summary>
    public delegate void ArrivedMessageHandler(ArrivedMessage message);
}
