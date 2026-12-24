# Changelog

## 2.0.0 (2026-12-24)

The way from the text to the printer was written anew. Receipts and code made for 1.x keep working; see [Upgrading from 1.x](https://github.com/BeratARPA/HTML-Thermal-Printer/blob/master/CHANGELOG.md#upgrading-from-1x) for the few differences.

### New in the library

- **Templates.** `{{customer.name}}`, `{{total:N2}}`, `{{#each items}}`, `{{#if paid}}`. The data is JSON, a dictionary, any object, or a value of Newtonsoft.Json or System.Text.Json.
- **Printing without a driver.** Receipts can be sent as ESC/POS commands, over the network (`tcp://192.168.1.50:9100`) or through a Windows printer.
- **New tags:** `<CUT>`, `<BEEP>`, `<FEED>`, `<RAW>`, `<C11>` for large text, `<L>left<R>right` on one line, each part with its own size (`<R11>`) if you like, `<J:L,R,R>` for the alignment of columns, and all tags also inside HTML elements.
- **Much more HTML and CSS:** a real cascade with selectors and variables, flex and grid, borders, `colspan` and `rowspan`, lists, right-to-left text.
- **Sharp codes:** QR codes and barcodes are drawn on whole printer dots, so that scanners read them on 58 and 80 mm paper.
- `PrintOptions` for paper width, copies, cut, cash drawer, resolution, language, font and more.
- `Print`, `PrintAsync`, `CreatePreview`, `CreatePreviewAsync`, `RenderPng` and `RenderEscPos`. Printing works from every thread. The jobs of `PrintAsync` keep their order, and a network printer that is switched off does not hold up the others.
- `PrinterInfo.GetStatus` tells whether a printer is ready, out of paper, open or switched off.
- Images can also be `data:` URIs, and `PrintOptions.AllowedImages` restricts where they come from when you do not trust the content.

### New in the desktop app

- A designer with live preview, samples, a data tab for templates, and export to PNG and ESC/POS files. It keeps a text that was not saved until the next start.
- A command line: `PrintHTML receipt.html --data order.json --printer Kitchen`.
- A local print service, so that web pages and other programs can print: `PrintHTML --serve`.
- English and Turkish.

### Fixed

- A second print from another thread failed with "The calling thread cannot access this object because a different thread owns it".
- Nothing was printed, and no error reported, when the driver did not name its printable area.
- One wrong detail stopped the whole receipt: a barcode with too few digits, a long text in `<BX>`, a time such as `12:30` in `<J>`, `width="50%"` on a picture, or CSS such as `1.2em` and `bolder`. Now the rest is printed, and a short notice stands in place of a wrong code or picture.
- On Turkish Windows, tags with a capital I such as `<DIV>` and `<PICTURE>` were not recognised.
- `A&B Market` lost its `&B`, and entities such as `&nbsp;` and `&#x20BA;` were printed as text.
- `<font>`, `<table>` and other HTML elements were taken for the line tags `<F>` and `<T>`. Text beside `<EB>` and `<DB>` vanished when the two stood on different lines, and on one line everything became bold. Lines of plain text were joined.
- `colspan` and empty cells moved the other cells of a table into wrong columns.
- CSS: a `<style>` rule without a semicolon at its end lost its last letter, an element with two classes got neither, and a class switched off the rules of the element.
- Every QR code and barcode left a file in the temp folder.
- Endless content could use up the memory. It is refused now, like receipts longer than 50 metres.

### Lighter

- One dependency (ZXing.Net) instead of four, and a package of about 0.3 MB.
- Copies of a receipt need no additional memory.

### Upgrading from 1.x

- `DoPrint`, `GeneratePreview`, `SetCharactersPerLine`, `AsyncPrintTask.Exec`, `PrinterInfo` and `RawPrinterHelper` are still there.
- Errors arrive as `PrintException`, with the original error inside.
- The package needs .NET Framework 4.7.1, or .NET 6 and later in a project that targets Windows, such as `net10.0-windows`. The `netstandard2.0` build, which only worked on Windows anyway, is gone.
- Gone, because they were internals: the namespaces `PrintHTML.Core.Formatters` and `PrintHTML.Core.HtmlConverter`, `ImageHelper` and `PrinterTools`.
- What looks different: the digits stand below barcodes (`text:0` hides them), `<J>` columns are as wide as their content, `<BX>` draws a real border, codes are black instead of grey, and the text uses the full width of the paper. Codes and pictures stand at the left like text unless `<C>`, `<R>` or `text-align` says otherwise; version 1 centered them after an HTML element such as `<div>`.

## 1.0.5 (2025-12-23)

- QR codes, barcodes and pictures: `<QR>`, `<BARCODE>`, `<PICTURE>` and `<img>`.

## 1.0.4 (2025-12-09)

- `<CASHDRAWER>` opens the cash drawer.
- Several tags on one line.
- The size of the text follows the width of the paper and the characters per line.

## 1.0.3 (2025-02-16)

- `<BX>` draws a box. The line tags were written anew.

## 1.0.2 (2025-01-11)

- `<ascii>`, and better alignment and widths in HTML tables.

## 1.0.1 (2025-01-06)

- The library is a package of its own, `PrintHTML.Core`.

## 1.0.0 (2025-01-04)

- The first version.
