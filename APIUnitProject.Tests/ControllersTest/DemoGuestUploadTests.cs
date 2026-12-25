using System.Net;
using System.Security.Claims;
using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;
using PropertyMaster.Application.Guests;
using PropertyMaster.WebApi.API.V1;

namespace APIUnitProject.Tests.ControllersTest
{
    /// <summary>
    /// Guest photo and document uploads sent over HTTP to the real controller: the demo guest gets 403 before the
    /// request body is read, staff get through.
    /// </summary>
    public class DemoGuestUploadTests : IAsyncLifetime
    {
        private readonly Mock<IMediator> _mediator = new();
        private WebApplication _app = null!;
        private HttpClient _client = null!;
        private bool _bodyRead;

        public async Task InitializeAsync()
        {
            _mediator.Setup(m => m.Send(It.IsAny<AddGuestFileCommand>(), It.IsAny<CancellationToken>())).ReturnsAsync("f1");
            var access = new Mock<IGuestMasterAccess>();
            access.Setup(a => a.ForUser(7, It.IsAny<CancellationToken>())).ReturnsAsync(new GuestAccess(true, true, new[] { 1 }));

            var builder = WebApplication.CreateBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddControllers().AddApplicationPart(typeof(GuestMasterController).Assembly);
            builder.Services.AddApiVersioning();
            builder.Services.AddAuthorization();
            builder.Services.AddSingleton(_mediator.Object);
            builder.Services.AddSingleton(access.Object);

            _app = builder.Build();
            _app.Use((http, next) =>
            {
                var claims = new List<Claim> { new("sub", "7") };
                if (http.Request.Headers.ContainsKey("X-Test-Guest")) claims.Add(new Claim("role", "Guest"));
                http.User = new ClaimsPrincipal(new ClaimsIdentity(claims, "test"));
                http.Request.Body = new WatchedStream(http.Request.Body, () => _bodyRead = true);
                return next(http);
            });
            _app.UseRouting();
            _app.UseAuthorization();
            _app.MapControllers();
            await _app.StartAsync();
            _client = new HttpClient { BaseAddress = new Uri(_app.Urls.First()) };
        }

        public async Task DisposeAsync()
        {
            _client.Dispose();
            await _app.DisposeAsync();
        }

        private Task<HttpResponseMessage> Send(string method, string path, bool guest)
        {
            var form = new MultipartFormDataContent { { new ByteArrayContent(new byte[] { 1, 2, 3 }), "file", "a.pdf" }, { new StringContent("Passport"), "type" } };
            var request = new HttpRequestMessage(new HttpMethod(method), $"/api/v1.0/GuestMaster/5/{path}") { Content = form };
            if (guest) request.Headers.Add("X-Test-Guest", "1");
            return _client.SendAsync(request);
        }

        [Theory]
        [InlineData("PUT", "photo")]
        [InlineData("POST", "documents")]
        public async Task DemoGuest_Gets403_BeforeTheFileIsRead(string method, string path)
        {
            var response = await Send(method, path, guest: true);

            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            Assert.Contains("demo guest", await response.Content.ReadAsStringAsync());
            Assert.False(_bodyRead);
            Assert.Empty(_mediator.Invocations);
        }

        [Theory]
        [InlineData("PUT", "photo")]
        [InlineData("POST", "documents")]
        public async Task Staff_CanStillUpload(string method, string path)
        {
            var response = await Send(method, path, guest: false);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.True(_bodyRead);
            _mediator.Verify(m => m.Send(It.Is<AddGuestFileCommand>(c => c.Data.Length == 3), It.IsAny<CancellationToken>()), Times.Once);
        }

        [Theory]
        [InlineData(true, HttpStatusCode.Forbidden, 0)]
        [InlineData(false, HttpStatusCode.NoContent, 1)]
        public async Task DeletingAFile_IsForStaffOnly(bool guest, HttpStatusCode expected, int sent)
        {
            var request = new HttpRequestMessage(HttpMethod.Delete, "/api/v1.0/GuestMaster/5/files/f1");
            if (guest) request.Headers.Add("X-Test-Guest", "1");

            Assert.Equal(expected, (await _client.SendAsync(request)).StatusCode);
            _mediator.Verify(m => m.Send(It.IsAny<DeleteGuestFileCommand>(), It.IsAny<CancellationToken>()), Times.Exactly(sent));
        }

        /// <summary>Reports when anything reads the request body.</summary>
        private sealed class WatchedStream : Stream
        {
            private readonly Stream _inner;
            private readonly Action _onRead;

            public WatchedStream(Stream inner, Action onRead) => (_inner, _onRead) = (inner, onRead);

            public override int Read(byte[] buffer, int offset, int count) { _onRead(); return _inner.Read(buffer, offset, count); }
            public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default) { _onRead(); return _inner.ReadAsync(buffer, ct); }
            public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct) { _onRead(); return _inner.ReadAsync(buffer, offset, count, ct); }

            public override bool CanRead => true;
            public override bool CanSeek => false;
            public override bool CanWrite => false;
            public override long Length => throw new NotSupportedException();
            public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
            public override void Flush() { }
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        }
    }
}
