# HTML Thermal Printer

[![NuGet](https://img.shields.io/nuget/v/PrintHTML.Core)](https://www.nuget.org/packages/PrintHTML.Core)
[![Downloads](https://img.shields.io/nuget/dt/PrintHTML.Core)](https://www.nuget.org/packages/PrintHTML.Core)
[![Build](https://github.com/BeratARPA/HTML-Thermal-Printer/actions/workflows/build.yml/badge.svg?branch=master)](https://github.com/BeratARPA/HTML-Thermal-Printer/actions/workflows/build.yml)
[![License](https://img.shields.io/github/license/BeratARPA/HTML-Thermal-Printer)](https://github.com/BeratARPA/HTML-Thermal-Printer/blob/master/LICENSE.txt)

[Download the app](https://github.com/BeratARPA/HTML-Thermal-Printer/releases/latest) · [NuGet package](https://www.nuget.org/packages/PrintHTML.Core) · [Changelog](https://github.com/BeratARPA/HTML-Thermal-Printer/blob/master/CHANGELOG.md) · [Türkçe](https://github.com/BeratARPA/HTML-Thermal-Printer/blob/master/README.tr.md)

Write a receipt in HTML or with a few short tags, fill it with your data and print it on any thermal printer.

![Printed receipts](https://raw.githubusercontent.com/BeratARPA/HTML-Thermal-Printer/master/Images/receipts.png)

- **PrintHTML.Core** is a small .NET library with a single dependency. It prints through the Windows driver or sends ESC/POS commands, also to printers in the network.
- **PrintHTML** is a small Windows app around it: a designer with live preview, a command line, and a print service for web pages.

Templates, QR codes, barcodes, pictures, paper cut and cash drawer are part of both.

## Quick start

The library works in every kind of Windows program, also in services and console programs. It needs .NET Framework 4.7.1, or .NET 6 and later. On modern .NET the project has to target Windows, so write this in the `.csproj` file first:

```xml
<TargetFramework>net10.0-windows</TargetFramework>
```

```bash
dotnet add package PrintHTML.Core
```

```csharp
using PrintHTML.Core.Services;

var printer = new PrinterService();

string receipt = @"
<C11><b>{{shop}}</b>
<F>-
{{#each items}}
<J:L,R>{{name}} | {{price:N2}}
{{/each}}
<F>-
<L11>TOTAL<R>{{total:N2}}
<C><QR w:120>https://example.com
<CUT>";

var options = new PrintOptions
{
    PrinterName = "Kitchen",
    Data = new
    {
        shop = "CORNER CAFE",
        items = new[] { new { name = "Tea", price = 2.50m }, new { name = "Apple pie", price = 4.90m } },
        total = 7.40m
    }
};

await printer.PrintAsync(receipt, options);
```

`PrinterName` is the name of a Windows printer, or `tcp://192.168.1.50:9100` for a printer in the network. Without it, the default printer is used.

```csharp
// Preview for a FlowDocumentScrollViewer
viewer.Document = await printer.CreatePreviewAsync(receipt, options);

// A picture, or the ESC/POS commands for a program of your own
byte[] png = printer.RenderPng(receipt, options);
byte[] commands = printer.RenderEscPos(receipt, options);

// Is the printer switched on, does it have paper? (PrintHTML.Core.Helpers)
PrinterStatus status = PrinterInfo.GetStatus("Kitchen");
```

## Receipts

A tag at the start of a line says how the line prints. Everything else is ordinary HTML, and both can be mixed freely.

| Tag | What it does |
|---|---|
| `<L>` `<C>` `<R>` | Left, center, right. `<L>Total<R>12.50` puts both parts on one line. |
| `<C11>` `<L10>` `<R01>` | Large text. The first digit makes it higher, the second one wider. In `<L>Total<R11>12.50` only the amount is large. |
| `<T>` | Bold line. `<EB>` switches bold on and `<DB>` off, also across lines. |
| `<F>=` | Fills the line with a pattern. |
| `<J:L,R,R>` | Columns, with a vertical bar between them as in the example above. Lines below each other share the widths, and the letters align the columns. |
| `<BX>` | Text in a box. |
| `<ascii>` | Big letters made of characters. |
| `<QR w:150 ecc:M>text` | QR code. `ecc` is the error correction: `L`, `M`, `Q` or `H`. |
| `<BARCODE:EAN13 w:200 h:60>data` | Barcode: `CODE128`, `CODE93`, `CODE39`, `EAN13`, `EAN8`, `UPCA`, `UPCE`, `ITF`, `CODABAR`, `PDF417`, `DATAMATRIX`, `AZTEC`. `text:0` hides the digits. |
| `<picture w:200>path` | Picture from a file, a web address or a `data:` URI. |
| `<CUT>` | Cuts the paper. What follows is a new receipt. |
| `<CASHDRAWER>` | Opens the cash drawer before anything is printed. `<CASHDRAWER:2>` opens the second one. |
| `<BEEP:2>` `<FEED:3>` | Beeps twice, feeds three lines. |
| `<RAW:1B 70 00 19 FA>` | Sends bytes to the printer, for everything else it can do. |

Sizes (`w`, `h`) are CSS pixels. 80 mm paper is about 270 wide, 58 mm paper about 180. Codes and pictures never get wider than the paper, and pictures keep their proportions.

**HTML and CSS:** headings, paragraphs, lists, pictures, tables with `colspan` and `rowspan`, and `<style>` with classes, selectors, variables and `@media print`. Borders, margins, `flex`, `grid`, `float` and right-to-left text work as well. Inside of elements a code needs a closing tag: `<td><qr w:80>text</qr></td>`. A picture is an `<img>` there: `<td><img src="logo.png" width="80"></td>`. JavaScript is out of scope; this is a printing layer, not a browser.

A wrong barcode or a missing picture prints a short notice in its place, and the rest of the receipt as usual.

## Templates

With `PrintOptions.Data` the receipt becomes a template. The data is a JSON text, a dictionary or any object.

| | |
|---|---|
| `{{customer.name}}` | A value. It cannot break the layout, whatever is in it. `{{{html}}}` inserts it as HTML. |
| `{{total:N2}}` `{{now:dd.MM.yyyy HH:mm}}` | [.NET formats](https://learn.microsoft.com/dotnet/standard/base-types/formatting-types) for numbers and dates, in the language of `PrintOptions.Culture`. |
| `{{#each items}} … {{else}} … {{/each}}` | Repeats its content; `else` is for an empty list. Inside there are `{{@number}}`, `{{@first}}`, `{{@last}}`, and `{{../table}}` for a value outside of the list. |
| `{{#if paid}} … {{else if total > 100}} … {{else}} … {{/if}}` | A choice. `==`, `!=`, `<`, `<=` and `>=` work as well, and `{{#unless paid}}`. |
| `{{! note }}` | A comment. |

A tag such as `{{#each items}}` alone on its line leaves no blank line. Mistakes are reported with line and column.

## Printers

- **Driver or ESC/POS.** Receipts go through the Windows driver, which works with every installed printer. `Mode = PrintMode.EscPos` sends them directly in the language of receipt printers, with cut and drawer in the same job. Printers with a `tcp://` address always use it.
- **Paper.** The width comes from the driver. It is 80 mm when the driver only knows office paper such as A4, and for `tcp://` printers. `PaperWidth = 58` sets it.
- **Text size.** 42 characters fit on a line of 80 mm paper and 32 on 58 mm. `CharactersPerLine` changes it.
- **Resolution.** ESC/POS assumes 203 dpi. Set `Dpi = 180` for printers such as the Epson TM-T88.
- **And more:** `Copies`, `CutPaper`, `OpenCashDrawer`, `Culture`, `FontFamily`, `FontSize`, `JobName`, `BaseDirectory` for the paths of pictures, and `AllowedImages`.

## The app

[Download the latest version](https://github.com/BeratARPA/HTML-Thermal-Printer/releases/latest), unpack it and start `PrintHTML.exe`. Windows 10 and 11 need nothing else. The program is not signed, so Windows may warn at the first start: choose *More info*, then *Run anyway*.

![The designer](https://raw.githubusercontent.com/BeratARPA/HTML-Thermal-Printer/master/Images/designer.png)

The preview follows every key stroke. *Samples* has a guide to the tags and finished receipts to start with, and *Insert* puts a tag at the cursor. A file can also stay open in your own editor; the preview then follows every time you save it there.

### Command line

```bat
PrintHTML receipt.html --printer "Kitchen"
PrintHTML receipt.html --data order.json --printer tcp://192.168.1.50 --cut
PrintHTML receipt.html --output receipt.png --width 58
type receipt.html | PrintHTML - --copies 2
```

Nothing opens on the screen. Placeholders such as `{{now}}` work without `--data` too. The exit code is 0 when the receipt was handed over, 1 when printing failed and 2 when the command is wrong. `PrintHTML --help` shows all options.

The command prompt does not wait for programs like this one. Write `start /wait PrintHTML …` when the next step needs the exit code; batch files wait by themselves.

### Print service

Lets a web page, or any other program on the same computer, print without a dialog:

```bat
PrintHTML --serve --printer "Kitchen" --allow https://pos.example.com
```

```js
await fetch("http://localhost:9123/print", {
  method: "POST",
  headers: { "Content-Type": "application/json" },
  body: JSON.stringify({ content: "<C11>{{shop}}\n<CUT>", data: { shop: "CORNER CAFE" } })
});
```

| | |
|---|---|
| `POST /print` | Prints and answers `{"ok":true}` or `{"ok":false,"error":"…"}`. |
| `POST /preview` | Answers with a PNG picture. |
| `GET /printers` | Names and states of the printers. |

Besides `content` and `data`, the JSON may have `printer`, `paperWidth`, `charactersPerLine`, `copies`, `mode` (`driver` or `escpos`), `dpi`, `cutPaper`, `openCashDrawer`, `culture` and `jobName`. `printer` is a printer that is installed in Windows; a `tcp://` address only works when it is the printer of the service itself. A receipt can also be sent as plain text or HTML, with these names in the address: `/print?printer=Kitchen&copies=2`.

- Only this computer can reach the service. Pages from `localhost` may print; every other page has to be named with `--allow`.
- `--token <text>` makes programs send a password: `Authorization: Bearer <text>`.
- Receipts that arrive this way cannot read files of the computer.
- Chrome and Edge ask the user once whether a page from the internet may reach this computer.
- An icon next to the clock shows that the service is running, and its menu can start it together with Windows. A double-click on it opens the window; the service follows the printer and the paper that are chosen there.
- What the command does not name comes from the settings of the app: port, password and allowed pages, and without `--printer` also the printer and its paper.
- Content without `data` is printed as it is. Send `"data": {}` when it contains placeholders such as `{{now}}`.
- Send the text as UTF-8. Windows PowerShell 5 only does so with `-ContentType "application/json; charset=utf-8"`.

## Good to know

- Columns made of characters need a font whose letters are all equally wide. The default is Consolas.
- Thermal paper knows only black and white. ESC/POS prints pictures as fine dots, but text and lines lighter than `#999` disappear.
- `PrintAsync` prints in the background. Wait for it before your program ends.
- Do you print content that others have written? With `AllowedImages = ImageSources.DataUri` it cannot read files or call addresses in your network.

## Upgrading from 1.x

`DoPrint`, `GeneratePreview` and your receipts keep working. The [changelog](https://github.com/BeratARPA/HTML-Thermal-Printer/blob/master/CHANGELOG.md#upgrading-from-1x) lists the few differences.

## Build

```bash
dotnet build -c Release
dotnet test -c Release
```

This needs the .NET 10 SDK or Visual Studio 2026; Visual Studio 2022 is too old. The app for all computers with Windows 10 or 11 is then in `PrintHTML/bin/Release/net471`. [CONTRIBUTING.md](https://github.com/BeratARPA/HTML-Thermal-Printer/blob/master/CONTRIBUTING.md) shows where things are and how a version is published.

Something prints wrong? [Open an issue](https://github.com/BeratARPA/HTML-Thermal-Printer/issues/new/choose) with the receipt and the name of the printer.

## License

[MIT](https://github.com/BeratARPA/HTML-Thermal-Printer/blob/master/LICENSE.txt). Barcodes are made with [ZXing.Net](https://github.com/micjahn/ZXing.Net), and `<ascii>` uses the FIGlet font "Standard". A program that contains the library has to pass on the texts of these licenses: [LICENSE.txt](https://github.com/BeratARPA/HTML-Thermal-Printer/blob/master/LICENSE.txt) and [THIRD-PARTY-NOTICES.txt](https://github.com/BeratARPA/HTML-Thermal-Printer/blob/master/THIRD-PARTY-NOTICES.txt).
