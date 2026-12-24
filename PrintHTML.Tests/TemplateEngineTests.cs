using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Dynamic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using PrintHTML.Core.Templates;
using Xunit;

namespace PrintHTML.Tests
{
    public class TemplateEngineTests
    {
        private static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");

        private static string Render(string template, object? data = null, CultureInfo? culture = null)
            => TemplateEngine.Render(template, data, culture ?? CultureInfo.InvariantCulture);

        // ----- A whole receipt -----

        private const string Receipt = """
            <T><C>{{shop.name}}
            <L>No: {{no:D6}}<R>{{date:dd.MM.yyyy HH:mm}}
            <F>-
            {{#each items}}
              {{! quantity only when it is not 1 }}
              {{#if qty != 1}}
            <J:L,R>{{qty}} x {{name}} | {{total:N2}}
              {{else}}
            <J:L,R>{{name}} | {{total:N2}}
              {{/if}}
              {{#if note}}
            <L>  * {{note}}
              {{/if}}
            {{else}}
            <C>No items
            {{/each}}
            <F>=
            <L>TOTAL<R>{{total:N2}} TL
            {{#unless paid}}
            <C>NOT PAID
            {{/unless}}
            """;

        [Fact]
        public void A_receipt_is_filled_from_json()
        {
            const string json = """
                {
                  "shop": { "name": "Köşe Büfe & Çay" },
                  "no": 42,
                  "date": "2024-03-05T14:30:00",
                  "items": [
                    { "qty": 2, "name": "Çay | Limonlu", "total": 30 },
                    { "qty": 1, "name": "Tost", "total": 1234.5, "note": "az \"acı\"\nsoğansız" },
                    { "qty": 0.5, "name": "Köfte (kg)", "total": 225.555, "note": "" }
                  ],
                  "total": 1490.055,
                  "paid": false
                }
                """;
            const string expected = """
                <T><C>Köşe Büfe &amp; Çay
                <L>No: 000042<R>05.03.2024 14:30
                <F>-
                <J:L,R>2 x Çay &#124; Limonlu | 30,00
                <J:L,R>Tost | 1.234,50
                <L>  * az &quot;acı&quot;<br data-soft/>soğansız
                <J:L,R>0,5 x Köfte (kg) | 225,56
                <F>=
                <L>TOTAL<R>1.490,06 TL
                <C>NOT PAID

                """;
            Assert.Equal(expected, Render(Receipt, json, Turkish));
        }

        [Fact]
        public void The_same_receipt_is_filled_from_objects()
        {
            var data = new
            {
                Shop = new Dictionary<string, string> { ["Name"] = "Corner" },
                No = 42,
                Date = new DateTime(2024, 3, 5, 14, 30, 0),
                Items = new List<object>(),
                Total = 0.0,
                Paid = true
            };
            const string expected = """
                <T><C>Corner
                <L>No: 000042<R>05.03.2024 14:30
                <F>-
                <C>No items
                <F>=
                <L>TOTAL<R>0.00 TL

                """;
            Assert.Equal(expected, Render(Receipt, data));
        }

        // ----- Values -----

        [Fact]
        public void Values_are_escaped_so_that_they_cannot_become_markup()
        {
            var data = new { x = "<b>\"A\" & 'B'</b>|C\r\nD\nE\rF" };
            Assert.Equal("&lt;b&gt;&quot;A&quot; &amp; &#39;B&#39;&lt;/b&gt;&#124;C<br data-soft/>D<br data-soft/>E<br data-soft/>F", Render("{{x}}", data));
            Assert.Equal(data.x, Render("{{{x}}}", data));
        }

        [Fact]
        public void Values_are_not_read_as_a_template()
            => Assert.Equal("{{b}} {{b}}", Render("{{a}} {{{a}}}", new { a = "{{b}}", b = "no" }));

        [Theory]
        [InlineData("{{missing}}")]
        [InlineData("{{missing.name}}")]
        [InlineData("{{text.missing.name}}")]
        [InlineData("{{list.7}}")]
        [InlineData("{{list.7.name}}")]
        [InlineData("{{nothing}}")]
        [InlineData("{{nothing:N2}}")]
        [InlineData("{{../text}}")]
        [InlineData("{{../../text}}")]
        [InlineData("{{@index}}")]
        [InlineData("{{@key}}")]
        [InlineData("{{list}}")]
        [InlineData("{{map}}")]
        public void Missing_values_and_values_without_text_print_nothing(string template)
            => Assert.Equal("[]", Render("[" + template + "]", """{"text":"x","nothing":null,"list":[1,2],"map":{"a":1}}"""));

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData(" \r\n")]
        [InlineData("null")]
        [InlineData("{}")]
        public void Data_can_be_empty(string? data)
            => Assert.Equal("a  b", Render("a {{x}} b{{#each items}}?{{/each}}", data));

        [Fact]
        public void Values_without_a_format_follow_the_culture()
        {
            var date = new DateTime(2024, 3, 5, 14, 30, 59);
            var data = new { number = 1234.5m, whole = 1000000, date, zoned = new DateTimeOffset(date, TimeSpan.FromHours(5)), yes = true, no = false };
            string expected = "1234,5 1000000 " + date.ToString("g", Turkish) + " " + date.ToString("g", Turkish) + " true false";
            Assert.Equal(expected, Render("{{number}} {{whole}} {{date}} {{zoned}} {{yes}} {{no}}", data, Turkish));
        }

        [Fact]
        public void The_current_culture_is_the_default()
            => Assert.Equal(1234.5m.ToString("N2"), TemplateEngine.Render("{{x:N2}}", new { x = 1234.5m }));

        // ----- Formats -----

        [Theory]
        [InlineData("{{n:N2}}", "1.234,50")]
        [InlineData("{{n:#,##0.0 'TL'}}", "1.234,5 TL")]
        [InlineData("{{ n : F1 }}", "1234,5")]
        [InlineData("{{s:N2}}", "1.234,50")] // a number in a string
        [InlineData("{{no:D6}}", "000042")] // D exists only for integers, but numbers in JSON are decimals
        [InlineData("{{serial:D22}}", "0012345678901234567890")]
        [InlineData("{{no:0000}}", "0042")]
        [InlineData("{{day:dd.MM.yyyy}}", "05.03.2024")]
        [InlineData("{{day:d MMMM yyyy, dddd}}", "5 Mart 2024, Salı")]
        [InlineData("{{time:HH:mm}}", "14:30")]
        [InlineData("{{sql:dd.MM.yyyy HH:mm:ss}}", "05.03.2024 14:30:15")]
        [InlineData("{{n:}}", "1234,5")]
        public void Formats_work_for_numbers_and_iso_dates(string template, string expected)
            => Assert.Equal(expected, Render(template,
                """{"n":1234.5,"s":"1234.5","no":42,"serial":12345678901234567890,"day":"2024-03-05","time":"2024-03-05T14:30:15.123456789","sql":"2024-03-05 14:30:15"}""", Turkish));

        [Theory]
        [InlineData("Table 5")]
        [InlineData("12,50")] // reading the comma as a thousands separator would print 1250
        [InlineData("1,234.50")]
        [InlineData("05.03.2024")]
        [InlineData("2024-13-45")]
        [InlineData("2024-01-15-001")]
        [InlineData("2024-03-05 -3")] // not a time zone
        [InlineData("0850 123 45 67")]
        [InlineData("")]
        public void Text_that_is_neither_a_number_nor_an_iso_date_ignores_the_format(string value)
            => Assert.Equal(value + value, Render("{{x:N2}}{{x:dd.MM.yyyy}}", new { x = value }, Turkish));

        [Theory]
        [InlineData("2026", "yyyy")]
        [InlineData("2026", "dd.MM.yyyy")]
        [InlineData("1430", "HH:mm")]
        [InlineData("1430", "t")]
        [InlineData("1.250", "D6")] // D is for integers only, and an order number must not stop the receipt
        [InlineData("2024-03-05", "N2")]
        [InlineData("2024-03-05", "C")]
        [InlineData("2024-03-05", "#,##0.00")]
        public void Text_ignores_a_format_that_is_made_for_something_else(string value, string format)
            => Assert.Equal(value, Render("{{x:" + format + "}}", new { x = value }));

        [Theory]
        [InlineData("d D f F g G m M o r s t T u y Y", "2024-03-05T14:30:15")]
        [InlineData("HH:mm d/M/yy yyyyMMdd %H HH.00 dd.MM.20yy", "2024-03-05T14:30:15")]
        [InlineData("c C2 e F0 g G n N2 p P0 0 # #,##0.00 0.0TL TL0.0 0%", "1234.5")]
        [InlineData("d D D8 N0 000000", "1234")]
        public void Numbers_and_dates_in_strings_take_every_format_of_the_real_ones(string formats, string text)
        {
            IFormattable value = text.Length > 10 ? DateTime.Parse(text, CultureInfo.InvariantCulture) : text.Length > 4 ? 1234.5m : (IFormattable)1234;
            foreach (string format in formats.Split(' '))
                Assert.Equal(value.ToString(format, Turkish), Render("{{{x:" + format + "}}}", new { x = text }, Turkish));
        }

        [Fact]
        public void Iso_dates_with_a_time_zone_are_printed_in_local_time()
        {
            string expected = new DateTime(2024, 3, 5, 21, 30, 0, DateTimeKind.Utc).ToLocalTime().ToString("yyyyMMdd HHmm");
            Assert.Equal(expected, Render("{{x:yyyyMMdd HHmm}}", new { x = "2024-03-05T21:30:00Z" }));
            Assert.Equal(expected, Render("{{x:yyyyMMdd HHmm}}", new { x = "2024-03-06T02:30:00.000+05:00" }));
        }

        [Fact]
        public void Now_is_the_current_time_unless_the_data_has_its_own()
        {
            DateTime before = DateTime.Now;
            var now = DateTime.ParseExact(Render("{{now:yyyy-MM-dd HH:mm:ss.fffffff}}"), "yyyy-MM-dd HH:mm:ss.fffffff", CultureInfo.InvariantCulture);
            Assert.InRange(now, before, DateTime.Now);
            Assert.Equal("5", Render("{{now}}", new { Now = 5 }));
        }

        // ----- Paths and scopes -----

        [Theory]
        [InlineData("{{customer.name}}", "Ada")]
        [InlineData("{{items.1.name}}", "Cake")]
        [InlineData("{{items[1].name}}", "Cake")]
        [InlineData("{{matrix[1][0]}}", "3")]
        [InlineData("{{matrix.1.0}}", "3")]
        [InlineData("{{@root.customer.name}}", "Ada")]
        [InlineData("{{this.customer.name}}", "Ada")]
        [InlineData("{{Customer.NAME}}", "Ada")]
        [InlineData("{{order-no}} {{ürün_1}}", "7 Çay")]
        [InlineData("{{thisWeek}}", "9")]
        [InlineData("{{[order no]}} {{customer.[e.mail]}}", "8 a@b")]
        public void Paths_reach_every_value(string template, string expected)
            => Assert.Equal(expected, Render(template, """
                {"customer":{"name":"Ada","e.mail":"a@b"},"items":[{"name":"Tea"},{"name":"Cake"}],"matrix":[[1,2],[3]],"order-no":7,"order no":8,"ürün_1":"Çay","thisWeek":9}
                """));

        [Fact]
        public void The_exact_name_wins_over_one_that_differs_in_case()
        {
            Assert.Equal("1 2 1", Render("{{Name}} {{name}} {{NAME}}", """{"Name":1,"name":2}"""));
            IDictionary<string, object?> expando = new ExpandoObject();
            expando["Name"] = 1;
            expando["name"] = 2;
            Assert.Equal("1 2 1", Render("{{Name}} {{name}} {{NAME}}", expando));
            Assert.Equal("inner", Render("{{#each items}}{{Name}}{{/each}}", """{"Name":"outer","items":[{"name":"inner"}]}"""));
        }

        [Fact]
        public void Keywords_ignore_case_in_every_culture()
            => Assert.Equal("0 a ", Render("{{#EACH This}}{{#IF THIS}}{{@Index}} {{@ROOT.0}} {{/if}}{{/Each}}", """["a"]""", Turkish));

        [Fact]
        public void Names_are_found_in_outer_scopes_too()
        {
            const string json = """{"currency":"TL","name":"shop","items":[{"name":"Tea","extras":["milk","sugar"]}]}""";
            Assert.Equal("Tea TL shop shop", Render("{{#each items}}{{name}} {{currency}} {{../name}} {{@root.name}}{{/each}}", json));
            Assert.Equal("milk/Tea/shop sugar/Tea/shop ",
                Render("{{#each items}}{{#each extras}}{{.}}/{{name}}/{{../../name}} {{/each}}{{/each}}", json));
        }

        [Fact]
        public void A_null_hides_the_same_name_in_outer_scopes()
            => Assert.Equal("[]", Render("{{#each items}}[{{note}}]{{/each}}", """{"note":"outer","items":[{"note":null}]}"""));

        [Fact]
        public void A_cell_missing_in_a_row_is_not_taken_from_an_outer_row()
            => Assert.Equal("Tea 5: milk , sugar 1, ", Render("{{#each rows}}{{0}} {{1}}: {{#each this.2}}{{0}} {{1}}, {{/each}}{{/each}}",
                """{"rows":[["Tea",5,[["milk"],["sugar",1]]]]}"""));

        [Fact]
        public void The_size_of_a_list_is_not_taken_for_a_missing_name()
        {
            Assert.Equal("5,-,", Render("{{#each this}}{{#if count}}{{count}}{{else}}-{{/if}},{{/each}}", """[{"count":5},{}]"""));
            Assert.Equal("9", Render("{{#each names}}{{length}}{{/each}}", """{"length":9,"names":["Tea"]}"""));
            Assert.Equal("9", Render("{{#each rows}}{{length}}{{/each}}", new { length = 9, rows = new[] { new[] { 1, 2 } } }));
            Assert.Equal("2 items", Render("{{items.Count}} items", """{"items":[1,2]}"""));
        }

        // ----- Loops -----

        [Fact]
        public void Loops_know_their_position()
        {
            Assert.Equal("0:1:true:false:a 1:2:false:false:b 2:3:false:true:c ",
                Render("{{#each this}}{{@index}}:{{@number}}:{{@first}}:{{@last}}:{{.}} {{/each}}", """["a","b","c"]"""));
            Assert.Equal("a, b, c", Render("{{#each this}}{{this}}{{#unless @last}}, {{/unless}}{{/each}}", """["a","b","c"]"""));
            Assert.Equal("1 2 ", Render("{{#each this}}{{#x}}{{@number}} {{/x}}{{/each}}", """[{"x":{"a":1}},{"x":{"a":1}}]"""));
            Assert.Equal("1.1 1.2 2.1 ", Render("{{#each this}}{{#each this}}{{../@number}}.{{@number}} {{/each}}{{/each}}", "[[0,0],[0]]"));
        }

        [Fact]
        public void Loops_run_over_the_entries_of_dictionaries_and_objects()
        {
            const string template = "{{#each pay}}{{@number}} {{@key}}={{this:N2}} {{/each}}";
            const string expected = "1 Cash=10.00 2 Card=5.50 ";
            Assert.Equal(expected, Render(template, """{"pay":{"Cash":10,"Card":5.5}}"""));
            Assert.Equal(expected, Render(template, new { pay = new { Cash = 10, Card = 5.5 } }));
        }

        [Fact]
        public void Loops_run_over_rows_and_pairs()
        {
            Assert.Equal("<J>Tea | 2\n<J>Cake | \n", Render("{{#each rows}}<J>{{0}} | {{1}}\n{{/each}}", """{"rows":[["Tea",2],["Cake"]]}"""));
            var pay = new List<KeyValuePair<string, int>> { new KeyValuePair<string, int>("Cash", 10), new KeyValuePair<string, int>("Card", 5) };
            Assert.Equal("Cash=10 Card=5 ", Render("{{#each pay}}{{key}}={{value}} {{/each}}", new { pay }));
        }

        [Theory]
        [InlineData("[]")]
        [InlineData("{}")]
        [InlineData("null")]
        [InlineData("\"text\"")]
        [InlineData("5")]
        [InlineData("true")]
        public void Loops_print_the_else_part_when_there_is_nothing_to_list(string value)
            => Assert.Equal("none", Render("{{#each x}}item{{else}}none{{/each}}", "{\"x\":" + value + "}"));

        [Fact]
        public void Lists_are_read_lazily_and_only_once()
        {
            int reads = 0;
            IEnumerable<int> Numbers()
            {
                for (int i = 1; i <= 3; i++) { reads++; yield return i; }
            }
            Assert.Equal("1 2 3 ", Render("{{#each x}}{{.}} {{/each}}", new { x = Numbers() }));
            Assert.Equal(3, reads);
        }

        // ----- Conditions -----

        [Theory]
        [InlineData("yes", true)]
        [InlineData("no", false)]
        [InlineData("nothing", false)]
        [InlineData("missing", false)]
        [InlineData("zero", false)]
        [InlineData("zeroDecimals", false)]
        [InlineData("five", true)]
        [InlineData("empty", false)]
        [InlineData("text", true)]
        [InlineData("emptyList", false)]
        [InlineData("list", true)]
        [InlineData("emptyMap", true)]
        [InlineData("five == 5", true)]
        [InlineData("five==5.0", true)]
        [InlineData("five != 5", false)]
        [InlineData("five > 4.99", true)]
        [InlineData("five > 5", false)]
        [InlineData("five < 5", false)]
        [InlineData("five >= 5", true)]
        [InlineData("five < 10", true)]
        [InlineData("five <= -5", false)]
        [InlineData("5 < ten", true)]
        [InlineData("numberInText == 12.5", true)]
        [InlineData("numberInText > 9", true)]
        [InlineData("text == \"paid\"", true)]
        [InlineData("text == 'paid'", true)]
        [InlineData("text == \"Paid\"", false)]
        [InlineData("text != \"a > b\"", true)]
        [InlineData("text > 5", false)]
        [InlineData("text < 5", false)]
        [InlineData("text != 5", true)]
        [InlineData("yes == true", true)]
        [InlineData("no == false", true)]
        [InlineData("yes == no", false)]
        [InlineData("nothing == null", true)]
        [InlineData("missing == null", true)]
        [InlineData("text != null", true)]
        [InlineData("missing == 0", false)]
        [InlineData("missing > 0", false)]
        [InlineData("five < ten", true)]
        [InlineData("list.0 == list.1", true)]
        [InlineData("[a > b] == 1", true)]
        [InlineData("day < \"2024-03-06\"", true)]
        [InlineData("day < now", true)]
        [InlineData("now < day", false)]
        [InlineData("paidText < totalText", true)] // 9.50 and 10.00, as text it would be the other way round
        [InlineData("paidText == \"9.5\"", true)]
        [InlineData("startText < endText", true)] // 7:00 and 8:00 UTC
        [InlineData("list != \"\"", true)]
        [InlineData("emptyMap == \"\"", false)]
        public void Conditions_compare_values(string condition, bool expected)
        {
            const string json = """
                {"yes":true,"no":false,"nothing":null,"zero":0,"zeroDecimals":0.00,"five":5,"ten":10,"empty":"","text":"paid","numberInText":"12.50",
                 "emptyList":[],"list":[0,0],"emptyMap":{},"a > b":1,"day":"2024-03-05","paidText":"9.50","totalText":"10.00",
                 "startText":"2024-03-05T10:00:00+03:00","endText":"2024-03-05T08:00:00Z"}
                """;
            Assert.Equal(expected ? "1" : "0", Render("{{#if " + condition + "}}1{{else}}0{{/if}}", json));
            Assert.Equal(expected ? "0" : "1", Render("{{#unless " + condition + "}}1{{else}}0{{/unless}}", json));
        }

        private enum Status { None, Paid }

        [Theory]
        [InlineData("status == \"Paid\"", true)]
        [InlineData("status == 1", true)]
        [InlineData("status", true)]
        [InlineData("sum == 0.3", true)] // 0.1 + 0.2 as double
        [InlineData("@root.long == sum", false)]
        [InlineData("utc == zoned", true)]
        [InlineData("zoned == \"2024-03-05T10:00:00Z\"", true)]
        [InlineData("huge > 5", true)]
        [InlineData("letter == \"A\"", true)]
        [InlineData("db", false)]
        [InlineData("db == null", true)]
        public void Conditions_understand_dotnet_types(string condition, bool expected)
        {
            var data = new
            {
                status = Status.Paid, sum = 0.1 + 0.2, @long = 5L, huge = double.MaxValue, letter = 'A', db = DBNull.Value,
                utc = new DateTime(2024, 3, 5, 10, 0, 0, DateTimeKind.Utc), zoned = new DateTimeOffset(2024, 3, 5, 13, 0, 0, TimeSpan.FromHours(3))
            };
            Assert.Equal(expected ? "1" : "0", Render("{{#if " + condition + "}}1{{else}}0{{/if}}", data));
        }

        [Theory]
        [InlineData(1, "one")]
        [InlineData(2, "two")]
        [InlineData(3, "three")]
        [InlineData(4, "many")]
        public void The_first_matching_branch_is_printed(int x, string expected)
            => Assert.Equal(expected, Render("{{#if x == 1}}one{{else if x == 2}}two{{else if x < 4}}three{{else}}many{{/if}}", new { x }));

        [Fact]
        public void A_long_chain_of_else_if_is_not_nested()
        {
            string chain = string.Concat(Enumerable.Range(1, 5000).Select(i => "{{else if x == " + i + "}}" + i));
            Assert.Equal("4999", Render("{{#if x == 0}}0" + chain + "{{/if}}", new { x = 4999 }));
        }

        // ----- Mustache sections -----

        [Fact]
        public void Sections_loop_switch_or_open_a_scope()
        {
            const string json = """{"items":[{"n":1},{"n":2}],"customer":{"name":"Ada"},"note":"hot","paid":true,"none":[],"zero":0,"name":"shop"}""";
            Assert.Equal("1 2 ", Render("{{#items}}{{n}} {{/items}}", json));
            Assert.Equal("Ada/shop", Render("{{#customer}}{{name}}/{{../name}}{{/customer}}", json));
            Assert.Equal("Note: hot", Render("{{#note}}Note: {{.}}{{/note}}", json));
            Assert.Equal("shop", Render("{{#paid}}{{this.name}}{{/paid}}", json));
            Assert.Equal("", Render("{{#none}}x{{/none}}{{#zero}}x{{/zero}}{{#missing}}x{{/missing}}", json));
            Assert.Equal("Ada", Render("{{# customer.name }}{{.}}{{/ customer.name }}", json));
        }

        [Fact]
        public void Inverted_sections_are_printed_when_there_is_nothing()
        {
            const string json = """{"items":[1],"none":[],"paid":false}""";
            Assert.Equal("abc", Render("{{^none}}a{{/none}}{{^paid}}b{{/paid}}{{^missing}}c{{/missing}}{{^items}}d{{/items}}", json));
        }

        // ----- Comments, literal braces and lines -----

        [Theory]
        [InlineData("a{{! comment }}b", "ab")]
        [InlineData("a{{!-- with }} and {{x}} --}}b", "ab")]
        [InlineData("a{{!----}}b{{!--}}c", "abc")]
        [InlineData("a{{!}}b", "ab")]
        [InlineData(@"\{{x}}", "{{x}}")]
        [InlineData(@"\{{{x}}}", "{{{x}}}")]
        [InlineData(@"\{{x}} {{x}}", "{{x}} 1")]
        [InlineData(@"C:\logos\\{{x}}", @"C:\logos\1")]
        [InlineData(@"\ \\ \{ {", @"\ \\ \{ {")]
        [InlineData("p{color:{{x}}}", "p{color:1}")]
        [InlineData("{\"a\":{{{x}}}}", "{\"a\":1}")]
        [InlineData("a}} b", "a}} b")]
        public void Comments_and_literal_braces(string template, string expected)
            => Assert.Equal(expected, Render(template, new { x = 1 }));

        [Theory]
        [InlineData("a\n{{#if x}}\nb\n{{/if}}\nc", "a\nb\nc")]
        [InlineData("a\r\n  {{#if x}}  \r\nb\r\n\t{{/if}}\r\nc", "a\r\nb\r\nc")]
        [InlineData("a\r{{#if x}}\rb\r{{/if}}\rc", "a\rb\rc")]
        [InlineData("{{#if x}}\nb\n{{else}}\nc\n{{/if}}", "b\n")]
        [InlineData("a\n{{#if x}}\nb\n  {{/if}}", "a\nb\n")] // the end of the template is the end of a line
        [InlineData("a\n{{! comment }}\nb", "a\nb")]
        [InlineData("a\n  {{!--\n long\n --}}  \nb", "a\nb")]
        [InlineData("{{#if x}}{{#if x}}\nb\n{{/if}} {{/if}}\nc", "b\nc")]
        [InlineData("a {{#if x}}\nb{{/if}}\nc", "a \nb\nc")] // text on the line
        [InlineData("a\n{{y}}\nb", "a\n\nb")] // not a block tag
        [InlineData("a\n\n{{#if x}}\n\nb\n{{/if}}\n\nc", "a\n\n\nb\n\nc")] // the other blank lines stay
        public void Block_tags_alone_on_a_line_leave_no_blank_line(string template, string expected)
            => Assert.Equal(expected, Render(template, new { x = 1 }));

        // ----- Data -----

        private class Product
        {
            public string Name { get; set; } = "Tea";
            public decimal Price = 2.5m;
            public Product? Parent { get; set; }
            public string this[int index] => "indexer";
            public string WriteOnly { set { } }
            protected string Hidden => "hidden";
            public static string Shared => "static";
            public virtual object Id => "base";
        }

        private class SpecialProduct : Product
        {
            public new int Name => 7;
            public override object Id => "derived";
        }

        [Fact]
        public void Public_properties_and_fields_of_objects_are_read()
        {
            const string template = "{{name}} {{price}} {{parent.name}} {{id}} [{{item}}{{writeOnly}}{{hidden}}{{shared}}]";
            Assert.Equal("Tea 2.5  base []", Render(template, new Product()));
            Assert.Equal("7 2.5 Tea derived []", Render(template, new SpecialProduct { Parent = new Product() }));
        }

        public static IEnumerable<object[]> Dictionaries()
        {
            IDictionary<string, object?> expando = new ExpandoObject();
            expando["Total"] = 5;
            yield return new object[] { new Dictionary<string, object?> { ["Total"] = 5 } };
            yield return new object[] { new Dictionary<string, int> { ["Total"] = 5 } };
            yield return new object[] { new SortedList<string, decimal> { ["Total"] = 5 } };
            yield return new object[] { new Hashtable { ["Total"] = 5 } };
            yield return new object[] { expando };
        }

        [Theory]
        [MemberData(nameof(Dictionaries), DisableDiscoveryEnumeration = true)]
        public void Every_kind_of_dictionary_is_read(object data)
        {
            Assert.Equal("5 5 5", Render("{{Total}} {{total}} {{this.TOTAL}}", data));
            Assert.Equal("Total=5", Render("{{#each this}}{{@key}}={{this}}{{/each}}", data));
            Assert.Equal("[][]", Render("[{{Count}}][{{this.Count}}]", data)); // only keys are names
            Assert.Equal("full", Render("{{#if this}}full{{/if}}", data));
        }

        [Fact]
        public void Keys_of_dictionaries_do_not_have_to_be_strings()
        {
            // SortedList and others throw when they are asked for a key of another type.
            const string template = "{{#names}}{{5}} {{this.5}} {{shop}}{{/names}}";
            Assert.Equal("five five A", Render(template, new { shop = "A", names = new Dictionary<int, string> { [5] = "five" } }));
            Assert.Equal("five five A", Render(template, new { shop = "A", names = new SortedList { [5] = "five" } }));
            Assert.Equal("2", Render("{{days.friday}}", new { days = new SortedList<DayOfWeek, int> { [DayOfWeek.Friday] = 2 } }));
        }

        [Fact]
        public void Groups_of_linq_have_a_key_and_items()
        {
            var groups = new[] { "Tea", "Toast", "Cake" }.GroupBy(name => name[0]);
            Assert.Equal("T:Tea,Toast, C:Cake, ", Render("{{#each this}}{{Key}}:{{#each this}}{{.}},{{/each}} {{/each}}", groups));
        }

        private class Broken : IEnumerable
        {
            public string Name => throw new InvalidOperationException("no database");
            public IEnumerator GetEnumerator()
            {
                yield return 1;
                yield return 2;
                throw new InvalidOperationException("no database");
            }
        }

        private class WithoutText
        {
            public override string ToString() => throw new InvalidOperationException("no database");
        }

        [Theory]
        [InlineData("a\n {{x.name}}")]
        [InlineData("a\n {{#if x.name == 1}}{{/if}}")]
        [InlineData("{{#if no}}\n {{else if x.name == 1}}{{/if}}")]
        [InlineData("a\n {{#each x}}\n{{.}}{{/each}}")]
        [InlineData("a\n {{text}}")]
        public void Errors_inside_the_data_are_reported_with_the_position_of_the_tag(string template)
        {
            var error = Assert.Throws<TemplateException>(() => Render(template, new { x = new Broken(), text = new WithoutText() }));
            Assert.Equal((2, 2), (error.Line, error.Column));
            Assert.Contains("no database", error.Message);
            Assert.IsType<InvalidOperationException>(error.InnerException);
        }

        // ----- Errors -----

        [Theory]
        [InlineData("{{x", 1, 1)]
        [InlineData("a\r\nb {{x}\n{{x}}", 2, 3)]
        [InlineData("{{x:N2} {{x}}", 1, 1)] // must not become a part of the format
        [InlineData("{{{x}}", 1, 1)]
        [InlineData("{{!-- a }}", 1, 1)]
        [InlineData("{{}}", 1, 1)]
        [InlineData("{{ }}", 1, 1)]
        [InlineData("{{a b}}", 1, 1)]
        [InlineData("{{a..b}}", 1, 1)]
        [InlineData("{{a.}}", 1, 1)]
        [InlineData("{{.a}}", 1, 1)]
        [InlineData("{{a[}}", 1, 1)]
        [InlineData("{{a[]}}", 1, 1)]
        [InlineData("{{a[\"b\"]}}", 1, 1)] // the quotes would be a part of the name
        [InlineData("{{@unknown}}", 1, 1)]
        [InlineData("{{&x}}", 1, 1)] // Mustache features that do not exist here must not fail silently
        [InlineData("{{> header}}", 1, 1)]
        [InlineData("{{=<% %>=}}", 1, 1)]
        [InlineData("{{upper x}}", 1, 1)]
        [InlineData("{{{#if x}}}{{/if}}", 1, 1)]
        [InlineData("a\n{{#if x}}\nb", 2, 1)]
        [InlineData("{{#each x}}{{#if x}}{{/each}}", 1, 21)]
        [InlineData("{{#x}}{{/y}}", 1, 7)]
        [InlineData("{{/if}}", 1, 1)]
        [InlineData("{{else}}", 1, 1)]
        [InlineData("{{#if x}}{{else}}{{else}}{{/if}}", 1, 18)]
        [InlineData("{{#if x}}{{else}}{{else if x}}{{/if}}", 1, 18)]
        [InlineData("{{#if x}}{{else x}}{{/if}}", 1, 10)]
        [InlineData("{{#if x}}{{else if}}{{/if}}", 1, 10)]
        [InlineData("{{#if}}{{/if}}", 1, 1)]
        [InlineData("{{#each}}{{/each}}", 1, 1)]
        [InlineData("{{#}}{{/}}", 1, 1)]
        [InlineData("{{#if x = 1}}{{/if}}", 1, 1)]
        [InlineData("{{#if x === 1}}{{/if}}", 1, 1)]
        [InlineData("{{#if x ==}}{{/if}}", 1, 1)]
        [InlineData("{{#if == 1}}{{/if}}", 1, 1)]
        [InlineData("{{#if x == \"a}}{{/if}}", 1, 1)]
        [InlineData("{{#if x && x}}{{/if}}", 1, 1)]
        [InlineData("{{#if !x}}{{/if}}", 1, 1)]
        [InlineData("{{#if x:N2}}{{/if}}", 1, 1)]
        [InlineData("{{#if x == 1 2}}{{/if}}", 1, 1)]
        [InlineData("{{#with x}}{{/with}}", 1, 1)]
        [InlineData("{{x:Q}}", 1, 1)]
        [InlineData("{{price:D2}}", 1, 1)] // D is for integers only
        [InlineData(" {{now:Q}}", 1, 2)]
        [InlineData("{{#if no}}{{x:N999999999}}{{/if}}", 1, 11)] // printing it would need 2 GB
        [InlineData("{{#if no}}{{x:N999999999\0}}{{/if}}", 1, 11)] // .NET stops reading at the \0
        public void Invalid_templates_are_reported_with_their_position(string template, int line, int column)
        {
            var error = Assert.Throws<TemplateException>(() => Render(template, new { x = 1, price = 1.5m }));
            Assert.Equal((line, column), (error.Line, error.Column));
        }

        [Fact]
        public void Error_messages_name_the_problem()
        {
            Assert.Equal("Expected {{/if}} but found {{/each}} (line 1, column 10)",
                Assert.Throws<TemplateException>(() => Render("{{#if x}}{{/each}}")).Message);
            Assert.InRange(Assert.Throws<TemplateException>(() => Render("{{#x}}{{/" + new string('y', 100_000) + "}}")).Message.Length, 1, 200);
            Assert.Contains("'total = 5'", Assert.Throws<TemplateException>(() => Render("{{#if total = 5}}{{/if}}")).Message);
            Assert.Contains("JSON", Assert.Throws<TemplateException>(() => Render("x", "{oops}")).Message);
        }

        [Fact]
        public void Null_is_rejected_as_a_template() => Assert.Throws<ArgumentNullException>(() => Render(null!));

        // ----- Limits -----

        [Fact]
        public void Blocks_can_be_nested_100_levels_deep()
        {
            string Nested(int depth) => string.Concat(Enumerable.Repeat("{{#if x}}", depth)) + "in" + string.Concat(Enumerable.Repeat("{{/if}}", depth));
            Assert.Equal("in", Render(Nested(100), new { x = 1 }));
            var error = Assert.Throws<TemplateException>(() => Render(Nested(101), new { x = 1 }));
            Assert.Equal(901, error.Column);
            Assert.Contains("100", error.Message);
            Assert.Throws<TemplateException>(() => Render(Nested(100_000), new { x = 1 }));
        }

        [Fact]
        public void Large_receipts_stay_far_below_the_limits()
        {
            var items = Enumerable.Range(1, 20_000).Select(i => new { Name = "Item " + i, Price = i }).ToList();
            string result = Render("{{#each items}}<J>{{name}} | {{price:N2}} | {{note}}\n{{/each}}", new { items });
            Assert.EndsWith("<J>Item 20000 | 20,000.00 | \n", result);
        }

        [Fact]
        public void Long_reports_with_many_missing_names_stay_below_the_limits()
        {
            // Every missing name is compared with all keys of the row and of the document.
            string keys = string.Concat(Enumerable.Range(0, 20).Select(i => "\"key" + i + "\":0,"));
            string rows = string.Join(",", Enumerable.Repeat("{" + keys + "\"name\":\"Tea\"}", 5000));
            string optional = string.Concat(Enumerable.Range(0, 10).Select(i => "{{#if optionalValue" + i + "}}x{{/if}}"));
            string result = Render("{{#each items}}{{name}}" + optional + "\n{{/each}}", "{" + keys + "\"items\":[" + rows + "]}");
            Assert.Equal(string.Concat(Enumerable.Repeat("Tea\n", 5000)), result);
        }

        public static TheoryData<string, string> HostileTemplates()
        {
            string Loops(int depth, string body)
                => string.Concat(Enumerable.Repeat("{{#each @root.list}}", depth)) + body + string.Concat(Enumerable.Repeat("{{/each}}", depth));

            string list = "\"list\":[" + string.Join(",", Enumerable.Repeat("0", 1000)) + "]";
            string longText = "\"" + new string('x', 1_000_000) + "\"";
            string manyNames = "{" + string.Concat(Enumerable.Range(0, 10_000).Select(i => "\"name" + i + "\":0,")) + list + "}";
            return new TheoryData<string, string>
            {
                { Loops(100, ""), "{" + list + "}" },
                { Loops(3, "x"), "{" + list + "}" },
                { Loops(2, new string('x', 1000)), "{" + list + "}" },
                { Loops(2, "{{@root.text}}"), "{\"text\":\"" + new string('&', 10_000) + "\"," + list + "}" },
                { Loops(2, string.Concat(Enumerable.Repeat("{{#if 0}}{{/if}}", 1000))), "{" + list + "}" },
                { Loops(2, "{{#if 0}}" + string.Concat(Enumerable.Repeat("{{else if 0}}", 5000)) + "{{/if}}"), "{" + list + "}" },
                { Loops(2, "{{" + new string('x', 200_000) + "}}"), "{" + list + "}" },
                { Loops(2, "{{missing}}"), manyNames },
                { Loops(2, "{{@root.missing}}"), manyNames },
                { Loops(2, "{{now" + string.Concat(Enumerable.Repeat(".Date", 10_000)) + ":d}}"), "{" + list + "}" },
                { Loops(2, "{{@root.list.0:" + new string('#', 100_000) + "}}"), "{" + list + "}" },
                { Loops(2, "{{@root.number:N0}}"), "{\"number\":\"" + new string('0', 1_000_000) + "1\"," + list + "}" },
                { Loops(2, "{{#if @root.a == @root.b}}{{/if}}"), "{\"a\":" + longText + ",\"b\":" + longText + "," + list + "}" }
            };
        }

        [Theory]
        [MemberData(nameof(HostileTemplates), DisableDiscoveryEnumeration = true)]
        public void Hostile_templates_are_stopped_quickly(string template, string json)
        {
            var watch = Stopwatch.StartNew();
            var error = Assert.Throws<TemplateException>(() => Render(template, json));
            Assert.Contains("too long", error.Message);
            Assert.InRange(watch.Elapsed.TotalSeconds, 0, 20);
        }

        [Fact]
        public void Endless_lists_are_stopped()
        {
            IEnumerable<int> Endless()
            {
                while (true) yield return 1;
            }
            Assert.Throws<TemplateException>(() => Render("{{#each x}}{{/each}}", new { x = Endless() }));
        }

        // ----- Values of JSON libraries -----

        [Fact]
        public void Values_of_json_libraries_print_like_their_text()
        {
            const string json = """{"name":"Çay <1>","paid":false,"note":null,"total":12.5,"date":"2024-03-05T14:30:00","items":[{"qty":2},{"qty":0}]}""";
            const string template = "{{name}} {{total:N2}} {{date:dd.MM.yyyy}} {{#if paid}}paid{{else}}open{{/if}}{{note}}{{#each items}} {{@number}}={{qty}}{{/each}} {{items.count}}";
            const string expected = "Çay &lt;1&gt; 12.50 05.03.2024 open 1=2 2=0 2";
            Assert.Equal(expected, Render(template, json));

            var readers = new List<Func<string, object?>> { JToken.Parse, JsonConvert.DeserializeObject<Dictionary<string, object>> };
#if NET
            readers.Add(text => System.Text.Json.Nodes.JsonNode.Parse(text));
            readers.Add(text => System.Text.Json.JsonSerializer.Deserialize<System.Text.Json.JsonElement>(text));
            readers.Add(text => System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, object>>(text));
#endif
            foreach (Func<string, object?> read in readers)
            {
                Assert.Equal(expected, Render(template, read(json)));
                Assert.Equal(expected, Render("{{#each orders}}" + template + "{{/each}}", new { orders = new[] { read(json) } }));
                Assert.Equal(expected, Render("{{#order}}" + template + "{{/order}}", new { order = read(json) }));
            }
        }

        [Fact]
        public void Lists_know_their_size_by_both_usual_names()
        {
            var data = new { array = new[] { 1, 2, 3 }, list = new List<int> { 1, 2 }, count = "outer" };
            Assert.Equal("3 3 2 2", Render("{{array.count}} {{array.length}} {{list.count}} {{list.Length}}", data));
            Assert.Equal("outer", Render("{{#list}}{{#if @first}}{{count}}{{/if}}{{/list}}", data));
        }
    }
}
