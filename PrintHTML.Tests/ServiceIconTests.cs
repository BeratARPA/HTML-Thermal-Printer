using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using Xunit;

namespace PrintHTML.Tests
{
    public class ServiceIconTests
    {
        [Theory]
        [InlineData(null)]
        [InlineData("secret")]
        public async Task The_service_of_another_program_is_noticed(string? token)
        {
            using (var server = new PrintServer(new PrintServerOptions { Port = 0, Token = token }))
            {
                server.Start();
                Assert.True(await ServiceIcon.IsOffered(new System.Uri(server.Address).Port));
            }
        }

        [Fact]
        public async Task Another_program_at_the_port_is_not_the_service()
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start(); // and it never answers
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            Assert.False(await ServiceIcon.IsOffered(port));
            listener.Stop();
            Assert.False(await ServiceIcon.IsOffered(port));
        }
    }
}
