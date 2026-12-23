using PrintHTML.Core.Services;
using Xunit;

namespace PrintHTML.Tests
{
    public class AccessRulesTests
    {
        [Theory]
        [InlineData("localhost")]
        [InlineData("LOCALHOST:9123")]
        [InlineData("127.0.0.1")]
        [InlineData("127.0.0.1:80")]
        [InlineData("[::1]")]
        [InlineData("[::1]:9123")]
        public void The_names_of_this_computer_are_allowed(string host) => AccessRules.CheckHost(TestRequest.Get("Host: " + host));

        [Theory]
        [InlineData("")]
        [InlineData("pos.example.com")]
        [InlineData("pos.example.com:9123")]
        [InlineData("localhost.")]
        [InlineData("localhost.example.com")]
        [InlineData("localhost:9123.example.com")]
        [InlineData("example.com:localhost")]
        [InlineData("localhost:")]
        [InlineData("localhost:123456")]
        [InlineData("localhost:9123, example.com")]
        [InlineData("me@localhost")]
        [InlineData("localhosts")]
        [InlineData("127.1")]
        [InlineData("127.0.0.2")]
        [InlineData("127.0.0.1.example.com")]
        [InlineData("127x0x0x1")]
        [InlineData("2130706433")]
        [InlineData("0.0.0.0:9123")]
        [InlineData("::1")]
        [InlineData("[::ffff:127.0.0.1]")]
        public void Other_names_are_refused(string host)
            => Assert.Equal(403, Assert.Throws<HttpException>(() => AccessRules.CheckHost(TestRequest.Get("Host: " + host))).Status);

        [Fact]
        public void The_host_has_to_be_named_once()
        {
            Assert.Equal(400, Assert.Throws<HttpException>(() => AccessRules.CheckHost(TestRequest.Get())).Status);
            Assert.Equal(400, Assert.Throws<HttpException>(() => AccessRules.CheckHost(TestRequest.Get("Host: localhost", "Host: example.com"))).Status);
        }

        [Theory]
        [InlineData("http://localhost")]
        [InlineData("http://localhost:3000")]
        [InlineData("https://127.0.0.1:8443")]
        [InlineData("http://[::1]:5000")]
        public void Pages_on_this_computer_are_allowed(string origin)
            => Assert.Equal(origin, new AccessRules(new PrintServerOptions()).CheckOrigin(TestRequest.Get("Origin: " + origin)));

        [Theory]
        [InlineData("")]
        [InlineData("null")] // a page from a file, or one that hides where it comes from
        [InlineData("https://example.com")]
        [InlineData("http://localhost.example.com")]
        [InlineData("http://localhost:3000.example.com")]
        [InlineData("http://localhost@example.com")]
        [InlineData("http://example.com/http://localhost")]
        [InlineData("http://localhost http://example.com")]
        [InlineData("http://127.0.0.1.example.com")]
        [InlineData("http://0.0.0.0")]
        [InlineData("chrome-extension://localhost")]
        [InlineData("https://shop.pos.example.com")]
        [InlineData("https://pos.example.com.evil.example")]
        [InlineData("https://pos.example.com:8443")]
        [InlineData("http://pos.example.com")]
        public void Other_pages_are_refused(string origin)
        {
            var rules = new AccessRules(new PrintServerOptions { AllowedOrigins = { "https://pos.example.com" } });

            Assert.Equal(403, Assert.Throws<HttpException>(() => rules.CheckOrigin(TestRequest.Get("Origin: " + origin))).Status);
        }

        [Fact]
        public void The_origin_may_not_be_named_twice()
        {
            HttpRequest request = TestRequest.Get("Origin: http://localhost", "Origin: https://example.com");

            Assert.Equal(400, Assert.Throws<HttpException>(() => new AccessRules(new PrintServerOptions()).CheckOrigin(request)).Status);
        }

        [Theory]
        [InlineData("https://pos.example.com", "https://pos.example.com")]
        [InlineData(" https://POS.example.com:443/sales?day=1 ", "https://pos.example.com")]
        [InlineData("http://192.168.1.20:8080/", "http://192.168.1.20:8080")]
        [InlineData("http://[2001:DB8::5]:8080", "http://[2001:db8::5]:8080")]
        [InlineData("https://kasa.örnek.com.tr", "https://kasa.xn--rnek-4qa.com.tr")]
        [InlineData("chrome-extension://abcdefghijklmnop", "chrome-extension://abcdefghijklmnop")]
        [InlineData("*", "https://example.com")]
        [InlineData("*", "null")]
        public void Listed_pages_are_allowed_however_their_address_is_written(string listed, string origin)
        {
            var rules = new AccessRules(new PrintServerOptions { AllowedOrigins = { "https://first.example.com", listed } });

            Assert.Equal(origin, rules.CheckOrigin(TestRequest.Get("Origin: " + origin)));
        }

        [Theory]
        [InlineData("")]
        [InlineData("null")]
        [InlineData("pos.example.com")]
        [InlineData("pos.example.com:8080")]
        [InlineData("localhost:3000")]
        [InlineData("/sales")]
        [InlineData("file:///C:/page.html")]
        [InlineData(@"\\server\page.html")]
        [InlineData("https://*.example.com")]
        [InlineData("https://a.example.com,https://b.example.com")]
        [InlineData("https://a.example.com https://b.example.com")]
        public void A_listed_page_that_is_no_address_is_an_error(string listed)
        {
            var options = new PrintServerOptions { AllowedOrigins = { listed } };

            Assert.Contains("'" + listed + "'", Assert.Throws<PrintException>(() => new AccessRules(options)).Message);
        }

        [Fact]
        public void Pictures_and_links_of_foreign_pages_are_refused()
        {
            var rules = new AccessRules(new PrintServerOptions { AllowedOrigins = { "https://pos.example.com" } });

            Assert.Null(rules.CheckOrigin(TestRequest.Get())); // a program
            foreach (string site in new[] { "none", "same-origin", "same-site" }) Assert.Null(rules.CheckOrigin(TestRequest.Get("Sec-Fetch-Site: " + site)));
            Assert.Equal(403, Assert.Throws<HttpException>(() => rules.CheckOrigin(TestRequest.Get("Sec-Fetch-Site: cross-site"))).Status);
            Assert.Equal("https://pos.example.com", rules.CheckOrigin(TestRequest.Get("Origin: https://pos.example.com", "Sec-Fetch-Site: cross-site")));
            Assert.Null(new AccessRules(new PrintServerOptions { AllowedOrigins = { "*" } }).CheckOrigin(TestRequest.Get("Sec-Fetch-Site: cross-site")));
        }

        [Theory]
        [InlineData("Authorization: Bearer s3cret Token")]
        [InlineData("Authorization: bearer  s3cret Token")]
        [InlineData("X-Token: s3cret Token")]
        public void The_token_opens_the_service(string header)
            => new AccessRules(new PrintServerOptions { Token = " s3cret Token " }).CheckToken(TestRequest.Get(header));

        [Theory]
        [InlineData("Accept: */*")]
        [InlineData("X-Token: ")]
        [InlineData("X-Token: s")]
        [InlineData("X-Token: s3cret token")]
        [InlineData("X-Token: s3cret Tokens")]
        [InlineData("X-Token: s3cret Tokens3cret Token")]
        [InlineData("Authorization: s3cret Token")]
        [InlineData("Authorization: Basic s3cret Token")]
        [InlineData("Authorization: Bearer")]
        [InlineData("Authorization: Bearer x")]
        public void Without_the_right_token_nothing_works(string header)
        {
            var rules = new AccessRules(new PrintServerOptions { Token = "s3cret Token" });

            HttpException error = Assert.Throws<HttpException>(() => rules.CheckToken(TestRequest.Get(header)));
            Assert.Equal(401, error.Status);
            Assert.Equal(new[] { "WWW-Authenticate: Bearer" }, error.Headers);
        }

        [Theory]
        [InlineData("şifre")] // browsers cannot send it
        [InlineData("")] // The service would be open for everyone, and nobody would notice.
        [InlineData(" \t")]
        public void A_token_that_cannot_work_is_an_error(string token)
            => Assert.Contains("token", Assert.Throws<PrintException>(() => new AccessRules(new PrintServerOptions { Token = token })).Message);
    }
}
