using System.Collections.Generic;
using System.Text;
using PrintHTML.Core.Templates;
using Xunit;

namespace PrintHTML.Tests
{
    public class JsonTests
    {
        [Theory]
        [InlineData("")]
        [InlineData("plain ğüşıöç ₺ 😀")]
        [InlineData("\"quoted\" \\ / \r\n\t\b\f\0\u001f\u007f\u2028\u2029")]
        [InlineData("half \ud83d pair \ude00")]
        public void Texts_survive_writing_and_reading(string text)
        {
            string json = Json.Quote(text);
            Assert.Equal(text, JsonParser.Parse(json));
            Assert.Equal(text, JsonParser.Parse(Encoding.UTF8.GetString(Encoding.UTF8.GetBytes(json)))); // through a file or the network
            Assert.DoesNotContain('\n', json);
        }

        [Theory]
        [InlineData("tr-TR")]
        [InlineData("en-US")]
        public void Values_do_not_depend_on_the_language(string culture) => Sta.Run(() =>
        {
            Assert.Equal("1.5", Json.Write(1.5));
            Assert.Equal("-7", Json.Write(-7));
            Assert.Equal("true", Json.Write(true));
            Assert.Equal("null", Json.Write(null));
            Assert.Equal("[\"a\", \"I\\\"i\"]", Json.Write(new List<string> { "a", "I\"i" }));
        }, culture);
    }
}
