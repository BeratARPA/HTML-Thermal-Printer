using System;
using System.Globalization;

namespace PrintHTML.Core.Templates
{
    /// <summary>Fills <c>{{placeholders}}</c> in a receipt template.</summary>
    /// <remarks>
    /// <c>{{total:N2}}</c> prints a value, <c>{{#each items}} ... {{else}} ... {{/each}}</c> repeats its content, and
    /// <c>{{#if paid}} ... {{else if total &gt; 100}} ... {{else}} ... {{/if}}</c> makes a choice.
    /// Values are escaped, so they cannot change the layout; <c>{{{html}}}</c> inserts a value as it is.
    /// </remarks>
    public static class TemplateEngine
    {
        /// <summary>Renders the template with the data (a JSON string, a dictionary or any object).</summary>
        /// <param name="template">Text with placeholders.</param>
        /// <param name="data">
        /// A string is read as JSON; JObject, JsonNode and JsonElement work, too. Null and an empty string mean that there are no values.
        /// </param>
        /// <param name="culture">For numbers and dates; the current culture when null.</param>
        /// <exception cref="TemplateException">The template or the JSON is not valid, a value cannot be printed, or the template runs too long.</exception>
        public static string Render(string template, object? data, CultureInfo? culture = null)
        {
            if (template == null) throw new ArgumentNullException(nameof(template));
            if (data is string json) data = string.IsNullOrWhiteSpace(json) ? null : JsonParser.Parse(json);
            return new TemplateRenderer(template, culture ?? CultureInfo.CurrentCulture).Render(TemplateParser.Parse(template), data);
        }
    }
}
