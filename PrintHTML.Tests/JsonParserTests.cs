using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using PrintHTML.Core.Templates;
using Xunit;

namespace PrintHTML.Tests
{
    public class JsonParserTests
    {
        [Theory]
        [InlineData("\"Tea\"", "Tea")]
        [InlineData("\"\"", "")]
        [InlineData(" true\r\n", true)]
        [InlineData("\tfalse", false)]
        [InlineData("null", null)]
        public void Simple_values_are_read(string json, object? expected)
            => Assert.Equal(expected, JsonParser.Parse(json));

        [Theory]
        [InlineData("0", "0")]
        [InlineData("-12.50", "-12.50")] // a price keeps its zeros
        [InlineData("0.1", "0.1")]
        [InlineData("1e3", "1000")]
        [InlineData("1E+3", "1000")]
        [InlineData("25E-1", "2.5")]
        [InlineData("8690000000012", "8690000000012")]
        [InlineData("79228162514264337593543950335", "79228162514264337593543950335")]
        public void Numbers_are_exact_decimals_in_every_culture(string json, string expected)
        {
            var number = Assert.IsType<decimal>(JsonParser.Parse(json));
            Assert.Equal(expected, number.ToString(CultureInfo.InvariantCulture));
        }

        [Fact]
        public void Numbers_that_do_not_fit_a_decimal_become_double()
            => Assert.Equal(-1.5e40, JsonParser.Parse("-1.5e40"));

        [Theory]
        [InlineData(@"""\""\\\/\b\f\n\r\t""", "\"\\/\b\f\n\r\t")]
        [InlineData(@"""\u00c7ay \u0131\u015F\u0131k""", "Çay ışık")]
        [InlineData(@"""\ud83d\ude00!""", "\U0001F600!")]
        [InlineData("\"Çay ışık \U0001F600\"", "Çay ışık \U0001F600")]
        public void Escapes_and_unicode_text_are_read(string json, string expected)
            => Assert.Equal(expected, JsonParser.Parse(json));

        [Fact]
        public void Objects_and_arrays_can_be_nested()
        {
            var root = Assert.IsType<Dictionary<string, object?>>(JsonParser.Parse(" { \"items\" : [ { \"qty\" : 2 } , [ ] , null ] , \"x\":{} } "));
            var items = Assert.IsType<List<object?>>(root["items"]);
            Assert.Equal(2m, Assert.IsType<Dictionary<string, object?>>(items[0])["qty"]);
            Assert.Empty(Assert.IsType<List<object?>>(items[1]));
            Assert.Null(items[2]);
            Assert.Empty(Assert.IsType<Dictionary<string, object?>>(root["x"]));
        }

        [Fact]
        public void Objects_keep_the_order_of_their_names_and_the_last_duplicate_wins()
        {
            var result = Assert.IsType<Dictionary<string, object?>>(JsonParser.Parse("{\"z\":1,\"a\":2,\"M\":3,\"z\":4}"));
            Assert.Equal(new[] { "z", "a", "M" }, result.Keys);
            Assert.Equal(4m, result["z"]);
        }

        [Fact]
        public void A_byte_order_mark_is_skipped()
        {
            Assert.Equal(1m, JsonParser.Parse("\uFEFF1"));
            Assert.Equal(1, Assert.Throws<TemplateException>(() => JsonParser.Parse("\uFEFFx")).Column);
        }

        [Theory]
        [InlineData("", 1, 1)]
        [InlineData("  ", 1, 3)]
        [InlineData("tru", 1, 1)]
        [InlineData("True", 1, 1)]
        [InlineData("NaN", 1, 1)]
        [InlineData("1 2", 1, 3)]
        [InlineData("[1,]", 1, 4)]
        [InlineData("[1 2]", 1, 4)]
        [InlineData("[1", 1, 3)]
        [InlineData("{\"a\":1,}", 1, 8)]
        [InlineData("{a:1}", 1, 2)]
        [InlineData("{'a':1}", 1, 2)]
        [InlineData("{\"a\" 1}", 1, 6)]
        [InlineData("{\"a\":1", 1, 7)]
        [InlineData("{\n  \"a\": 1\n  \"b\": 2\n}", 3, 3)]
        [InlineData("{\r\n  \"a\": x\r\n}", 2, 8)]
        [InlineData("[\r1,\r?]", 3, 1)]
        [InlineData("// comment\n1", 1, 1)]
        [InlineData("01", 1, 2)]
        [InlineData("1.", 1, 3)]
        [InlineData(".5", 1, 1)]
        [InlineData("+5", 1, 1)]
        [InlineData("-", 1, 2)]
        [InlineData("1e", 1, 3)]
        [InlineData("- 5", 1, 2)]
        [InlineData("[1.\n5]", 1, 4)]
        [InlineData("1e999", 1, 1)]
        [InlineData("1\u0661", 1, 2)] // a digit for char.IsDigit, but not for JSON
        [InlineData("[\"Tea", 1, 2)]
        [InlineData("\"a\\", 1, 1)]
        [InlineData("\"C:\\logo.png\"", 1, 4)]
        [InlineData("\"\\u12G4\"", 1, 2)]
        [InlineData("\"\\u12", 1, 2)]
        [InlineData("\"\\u+123\"", 1, 2)]
        [InlineData("\"\\u00e\0\"", 1, 2)] // number parsers of .NET ignore zero characters at the end
        [InlineData("\"line\nbreak\"", 1, 6)]
        [InlineData("\"tab\there\"", 1, 5)]
        [InlineData("\u00A01", 1, 1)]
        public void Invalid_json_is_reported_with_its_position(string json, int line, int column)
        {
            var error = Assert.Throws<TemplateException>(() => JsonParser.Parse(json));
            Assert.Equal((line, column), (error.Line, error.Column));
            Assert.Contains("JSON", error.Message);
        }

        [Fact]
        public void Error_messages_say_what_is_wrong()
        {
            Assert.Equal("The JSON data is not valid: expected ',' or '}' but found '\"' (line 2, column 1)",
                Assert.Throws<TemplateException>(() => JsonParser.Parse("{\"a\":1\n\"b\":2}")).Message);
            Assert.Contains("the end of the text", Assert.Throws<TemplateException>(() => JsonParser.Parse("[1,")).Message);
            // Copied text can contain blanks that cannot be seen and quotes that look right.
            Assert.Contains("U+00A0", Assert.Throws<TemplateException>(() => JsonParser.Parse("{\u00A0\"a\":1}")).Message);
            Assert.Contains("U+200B", Assert.Throws<TemplateException>(() => JsonParser.Parse("{\u200B\"a\":1}")).Message);
            Assert.Contains("U+201C", Assert.Throws<TemplateException>(() => JsonParser.Parse("{\u201Ca\u201D:1}")).Message);
        }

        [Fact]
        public void Nesting_is_limited_so_that_hostile_json_cannot_overflow_the_stack()
        {
            object? value = JsonParser.Parse(new string('[', 100) + new string(']', 100));
            for (int depth = 1; depth < 100; depth++) value = Assert.IsType<List<object?>>(value).Single();
            Assert.Empty(Assert.IsType<List<object?>>(value));

            Assert.Equal(101, Assert.Throws<TemplateException>(() => JsonParser.Parse(new string('[', 101) + new string(']', 101))).Column);
            Assert.Throws<TemplateException>(() => JsonParser.Parse(new string('[', 1_000_000)));
            Assert.Throws<TemplateException>(() => JsonParser.Parse(string.Concat(Enumerable.Repeat("{\"a\":", 100_000))));
        }

        [Fact]
        public void Long_flat_lists_are_not_limited()
            => Assert.Equal(200_000, Assert.IsType<List<object?>>(JsonParser.Parse("[" + string.Join(",", Enumerable.Repeat("[]", 200_000)) + "]")).Count);

        [Fact]
        public void Null_is_rejected() => Assert.Throws<ArgumentNullException>(() => JsonParser.Parse(null!));
    }
}
