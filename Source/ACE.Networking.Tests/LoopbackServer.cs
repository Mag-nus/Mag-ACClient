using System;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;

namespace ACE.Networking.Tests
{
    /// <summary>
    /// The two UDP ports of a server, on the loopback address.
    /// It only moves bytes: <see cref="TestServer"/> builds and reads the packets.
    /// </summary>
    internal sealed class LoopbackServer : IDisposable
    {
        private static readonly TimeSpan timeout = TimeSpan.FromSeconds(10);

        public LoopbackServer()
        {
            // Any free port whose neighbour is free too.
            for (var attempt = 0; ; attempt++)
            {
                Primary = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
                Primary.Bind(new IPEndPoint(IPAddress.Loopback, 0));
                Port = ((IPEndPoint)Primary.LocalEndPoint).Port;

                Secondary = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
                try
                {
                    Secondary.Bind(new IPEndPoint(IPAddress.Loopback, Port + 1));
                    return;
                }
                catch (SocketException) when (attempt < 20)
                {
                    Primary.Dispose();
                    Secondary.Dispose();
                }
            }
        }

        public Socket Primary { get; }

        public Socket Secondary { get; }

        public int Port { get; }

        /// <summary>
        /// Where the client's last datagram came from.
        /// </summary>
        public EndPoint Client { get; private set; }

        public async Task<byte[]> ReceiveAsync(Socket socket)
        {
            var buffer = new byte[1024];
            var result = await socket.ReceiveFromAsync(new ArraySegment<byte>(buffer), SocketFlags.None, new IPEndPoint(IPAddress.Loopback, 0)).WaitAsync(timeout);

            Client = result.RemoteEndPoint;
            return buffer.AsSpan(0, result.ReceivedBytes).ToArray();
        }

        public Task SendAsync(Socket socket, byte[] datagram)
        {
            return socket.SendToAsync(new ArraySegment<byte>(datagram), SocketFlags.None, Client);
        }

        public void Dispose()
        {
            Primary.Dispose();
            Secondary.Dispose();
        }
    }
}
