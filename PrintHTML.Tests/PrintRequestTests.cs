using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using PrintHTML.Core.Services;
using Xunit;

namespace PrintHTML.Tests
{
    public class PrintRequestTests
    {
        private const string Json = "application/json";

        [Fact]
        public void All_settings_of_a_JSON_body_are_used()
        {
            var request = new PrintRequest(TestRequest.Post("/print", Json + "; charset=utf-8", @"{ ""content"": ""Çay {{x}}"", ""data"": { ""x"": 1 }, ""printer"": "" Kitchen "",
                ""paperWidth"": 57.5, ""charactersPerLine"": 32, ""copies"": 2, ""mode"": ""escpos"", ""dpi"": 180, ""cutPaper"": true, ""openCashDrawer"": true,
                ""culture"": ""tr-TR"", ""jobName"": ""Table 5"" }"), new PrintOptions());

            Assert.Equal("Çay {{x}}", request.Content);
            Assert.Equal(1m, Assert.IsType<Dictionary<string, object?>>(request.Options.Data)["x"]);
            AssertSettings(request.Options);
        }

        [Fact]
        public void The_query_string_has_the_same_settings_for_a_text_body()
        {
            var request = new PrintRequest(TestRequest.Post("/print?data=%7B%22x%22:1%7D&PRINTER=Kitchen&paperwidth=57.5&CHARACTERSPERLINE=32&Copies=2&mode=ESCPOS&DPI=180"
                + "&cutpaper=1&OPENCASHDRAWER=TRUE&culture=TR-tr&jobname=Table+5", "text/html", "Çay {{x}}"), new PrintOptions());

            Assert.Equal("Çay {{x}}", request.Content);
            Assert.Equal("{\"x\":1}", request.Options.Data);
            AssertSettings(request.Options);
        }

        private static void AssertSettings(PrintOptions options)
        {
            Assert.Equal("Kitchen", options.PrinterName);
            Assert.Equal(57.5, options.PaperWidth);
            Assert.Equal(32, options.CharactersPerLine);
            Assert.Equal(2, options.Copies);
            Assert.Equal(PrintMode.EscPos, options.Mode);
            Assert.Equal(180, options.Dpi);
            Assert.True(options.CutPaper);
            Assert.True(options.OpenCashDrawer);
            Assert.Equal("tr-TR", options.Culture!.Name);
            Assert.Equal("Table 5", options.JobName);
        }

        [Fact]
        public void What_is_not_sent_comes_from_the_defaults_and_they_never_change()
        {
            var defaults = new PrintOptions
            {
                PrinterName = "Bar", CharactersPerLine = 40, PaperWidth = 76, Copies = 3, Mode = PrintMode.EscPos, Data = "{}", Culture = CultureInfo.GetCultureInfo("de-DE"),
                FontFamily = "Courier New", FontSize = 11, JobName = "Bon", BaseDirectory = "x", AllowedImages = ImageSources.DataUri, Dpi = 300, OpenCashDrawer = true, CutPaper = true
            };
            Assert.All(Values(new PrintOptions()).Zip(Values(defaults), (standard, value) => (standard, value)), pair => Assert.NotEqual(pair.standard, pair.value));
            object?[] before = Values(defaults);

            Assert.Equal(before, Values(new PrintRequest(TestRequest.Post("/print", Json, "{\"content\":\"\",\"printer\":\" \",\"culture\":\"\",\"copies\":null}"), defaults).Options));

            var changed = new PrintRequest(TestRequest.Post("/print?copies=1&mode=driver&cutPaper=false&openCashDrawer=0&dpi=0&paperWidth=0&charactersPerLine=0", "", "x"), defaults);
            Assert.Equal(new object[] { 1, PrintMode.Driver, false, false, 0, 0.0, 0 }, new object[]
            {
                changed.Options.Copies, changed.Options.Mode, changed.Options.CutPaper, changed.Options.OpenCashDrawer, changed.Options.Dpi, changed.Options.PaperWidth, changed.Options.CharactersPerLine
            });
            Assert.Equal(before, Values(defaults));
        }

        private static object?[] Values(PrintOptions options) => typeof(PrintOptions).GetProperties().OrderBy(property => property.Name, StringComparer.Ordinal).Select(property => property.GetValue(options)).ToArray();

        [Fact]
        public void Files_of_the_computer_are_never_allowed_as_pictures()
        {
            var request = new PrintRequest(TestRequest.Post("/print", "text/plain", "x"), new PrintOptions { AllowedImages = ImageSources.All });

            Assert.Equal(ImageSources.DataUri | ImageSources.Web, request.Options.AllowedImages);
        }

        [Theory]
        [InlineData("\"5\"", "\"5\"")] // stays a text and does not become a number
        [InlineData("\"a \\\"b\\\"\"", "\"a \\\"b\\\"\"")]
        [InlineData("5", "5")]
        [InlineData("true", "True")]
        [InlineData("null", null)]
        public void Data_can_be_every_JSON_value(string json, string? expected)
        {
            var request = new PrintRequest(TestRequest.Post("/print", Json, "{\"content\":\"{{.}}\",\"data\":" + json + "}"), new PrintOptions());

            Assert.Equal(expected, request.Options.Data == null ? null : Convert.ToString(request.Options.Data, CultureInfo.InvariantCulture));
        }

        [Theory]
        [InlineData("\"copys\":2", "copys")]
        [InlineData("\"\":2", "''")]
        [InlineData("\"fontFamily\":\"Arial\"", "fontFamily")]
        [InlineData("\"allowedImages\":\"All\"", "allowedImages")]
        [InlineData("\"copys\":null", "copys")]
        [InlineData("\"Content\":\"y\"", "Content")]
        [InlineData("\"printer\":5", "printer")]
        [InlineData("\"jobName\":{}", "jobName")]
        [InlineData("\"copies\":0", "copies")]
        [InlineData("\"copies\":101", "copies")]
        [InlineData("\"copies\":1.5", "copies")]
        [InlineData("\"copies\":\"two\"", "copies")]
        [InlineData("\"copies\":\"\"", "copies")]
        [InlineData("\"copies\":true", "copies")]
        [InlineData("\"copies\":1e300", "copies")]
        [InlineData("\"copies\":[1]", "copies")]
        [InlineData("\"paperWidth\":\"57,5\"", "paperWidth")]
        [InlineData("\"paperWidth\":19", "paperWidth")]
        [InlineData("\"paperWidth\":401", "paperWidth")]
        [InlineData("\"charactersPerLine\":-1", "charactersPerLine")]
        [InlineData("\"charactersPerLine\":1000", "charactersPerLine")]
        [InlineData("\"dpi\":71", "dpi")]
        [InlineData("\"dpi\":99999999999", "dpi")]
        [InlineData("\"mode\":\"pdf\"", "mode")]
        [InlineData("\"mode\":1", "mode")]
        [InlineData("\"cutPaper\":\"yes\"", "cutPaper")]
        [InlineData("\"cutPaper\":2", "cutPaper")]
        [InlineData("\"culture\":\"turkish\"", "culture")]
        [InlineData("\"culture\":\"tr_TR\"", "culture")]
        public void A_wrong_setting_is_refused_with_its_name(string setting, string name)
        {
            HttpException error = Fail(TestRequest.Post("/print", Json, "{\"content\":\"x\"," + setting + "}"));

            Assert.Equal(400, error.Status);
            Assert.Contains(name, error.Message);
        }

        [Theory]
        [InlineData("/print?copys=2", "copys")]
        [InlineData("/print?copies=2&COPIES=3", "COPIES")]
        [InlineData("/print?content=y", "content")] // the body is the content already
        [InlineData("/print?cutPaper", "cutPaper")]
        [InlineData("/print?copies=%", "%25")]
        public void A_wrong_query_string_is_refused(string address, string hint)
        {
            HttpException error = Fail(TestRequest.Post(address, "text/plain", "x"));

            Assert.Equal(400, error.Status);
            Assert.Contains(hint, error.Message);
        }

        [Theory]
        [InlineData("", "", 400)]
        [InlineData(Json, "", 400)]
        [InlineData(Json, "{}", 400)]
        [InlineData(Json, "{\"content\":null}", 400)]
        [InlineData(Json, "{\"content\":\"\"}", 400)]
        [InlineData(Json, "{\"content\":\"\",\"cutPaper\":true}", 400)]
        [InlineData(Json, "{\"content\":5}", 400)]
        [InlineData(Json, "[\"content\"]", 400)]
        [InlineData(Json, "\"Hello\"", 400)]
        [InlineData(Json, "{\"content\":\"x\"", 400)]
        [InlineData(Json, "content=x", 400)]
        [InlineData("multipart/form-data; boundary=x", "--x\r\n\r\nHello\r\n--x--", 415)]
        public void A_body_without_a_receipt_is_refused(string contentType, string body, int status)
            => Assert.Equal(status, Fail(TestRequest.Post("/print", contentType, body)).Status);

        [Theory]
        [InlineData("text/plain")]
        [InlineData("application/x-www-form-urlencoded")] // curl sends this when nobody says anything else
        [InlineData("")]
        public void Every_other_text_is_the_receipt_itself(string contentType)
            => Assert.Equal("{\"a\":\"b=c&d\"}", new PrintRequest(TestRequest.Post("/print", contentType, "{\"a\":\"b=c&d\"}"), new PrintOptions()).Content);

        [Theory]
        [InlineData("/print?openCashDrawer=1", "", "")]
        [InlineData("/print", Json, "{\"openCashDrawer\":true}")]
        public void The_cash_drawer_can_be_opened_without_a_receipt(string address, string contentType, string body)
        {
            var request = new PrintRequest(TestRequest.Post(address, contentType, body), new PrintOptions());

            Assert.Equal("", request.Content);
            Assert.True(request.Options.OpenCashDrawer);
        }

        [Theory]
        [InlineData("tr")]
        [InlineData("TR-tr")]
        [InlineData("az-Latn-AZ")]
        [InlineData("zh-CN")] // Modern .NET lists it only as zh-Hans-CN.
        public void The_languages_of_Windows_are_known(string culture)
            => Assert.Equal(culture, new PrintRequest(TestRequest.Post("/print?culture=" + culture, "text/plain", "x"), new PrintOptions()).Options.Culture!.Name, ignoreCase: true);

        [Theory]
        [InlineData("{\"#\":1}")]
        [InlineData("{\"content\":\"x\",\"printer\":\"#\"}")]
        public void An_endless_name_does_not_come_back(string body)
            => Assert.InRange(Fail(TestRequest.Post("/print", Json, body.Replace("#", new string('x', 100000)))).Message.Length, 1, 300);

        private static HttpException Fail(HttpRequest request) => Assert.Throws<HttpException>(() => new PrintRequest(request, new PrintOptions()));
    }
}
