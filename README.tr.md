# HTML Thermal Printer

[![NuGet](https://img.shields.io/nuget/v/PrintHTML.Core)](https://www.nuget.org/packages/PrintHTML.Core)
[![İndirme](https://img.shields.io/nuget/dt/PrintHTML.Core)](https://www.nuget.org/packages/PrintHTML.Core)
[![Build](https://github.com/BeratARPA/HTML-Thermal-Printer/actions/workflows/build.yml/badge.svg?branch=master)](https://github.com/BeratARPA/HTML-Thermal-Printer/actions/workflows/build.yml)
[![Lisans](https://img.shields.io/github/license/BeratARPA/HTML-Thermal-Printer)](https://github.com/BeratARPA/HTML-Thermal-Printer/blob/master/LICENSE.txt)

[Uygulamayı indirin](https://github.com/BeratARPA/HTML-Thermal-Printer/releases/latest) · [NuGet paketi](https://www.nuget.org/packages/PrintHTML.Core) · [Değişiklikler](https://github.com/BeratARPA/HTML-Thermal-Printer/blob/master/CHANGELOG.md) · [English](https://github.com/BeratARPA/HTML-Thermal-Printer/blob/master/README.md)

Fişi HTML ile veya birkaç kısa etiketle yazın, verinizle doldurun, istediğiniz termal yazıcıdan basın.

![Basılmış fişler](https://raw.githubusercontent.com/BeratARPA/HTML-Thermal-Printer/master/Images/receipts.png)

- **PrintHTML.Core**, tek bir bağımlılığı olan küçük bir .NET kütüphanesidir. Windows sürücüsüyle basar veya ESC/POS komutları gönderir; ağdaki yazıcılardan da basar.
- **PrintHTML**, bunun üzerine kurulu küçük bir Windows uygulamasıdır: canlı önizlemeli tasarım ekranı, komut satırı ve web sayfaları için yazdırma servisi.

Şablonlar, karekodlar, barkodlar, resimler, kağıt kesme ve para çekmecesi ikisinde de vardır.

## Hızlı başlangıç

Kütüphane, servisler ve konsol programları dahil her tür Windows programında kullanılabilir. .NET Framework 4.7.1 veya .NET 6 ve sonrası gerekir. Yeni .NET'te projenin hedefi Windows olmalıdır; önce `.csproj` dosyasına şunu yazın:

```xml
<TargetFramework>net10.0-windows</TargetFramework>
```

```bash
dotnet add package PrintHTML.Core
```

```csharp
using System.Globalization;
using PrintHTML.Core.Services;

var printer = new PrinterService();

string receipt = @"
<C11><b>{{shop}}</b>
<F>-
{{#each items}}
<J:L,R>{{name}} | {{price:N2}}
{{/each}}
<F>-
<L11>TOPLAM<R>{{total:N2}}
<C><QR w:120>https://example.com
<CUT>";

var options = new PrintOptions
{
    PrinterName = "Mutfak",
    Culture = new CultureInfo("tr-TR"),
    Data = new
    {
        shop = "KÖŞE KAFE",
        items = new[] { new { name = "Çay", price = 25m }, new { name = "Elmalı turta", price = 140m } },
        total = 165m
    }
};

await printer.PrintAsync(receipt, options);
```

`PrinterName`, Windows'taki yazıcının adıdır; ağdaki bir yazıcı için `tcp://192.168.1.50:9100` de yazılabilir. Boş bırakılırsa varsayılan yazıcı kullanılır.

```csharp
// FlowDocumentScrollViewer için önizleme
viewer.Document = await printer.CreatePreviewAsync(receipt, options);

// Resim olarak veya kendi programınız için ESC/POS komutları olarak
byte[] png = printer.RenderPng(receipt, options);
byte[] commands = printer.RenderEscPos(receipt, options);

// Yazıcı açık mı, kağıdı var mı? (PrintHTML.Core.Helpers)
PrinterStatus status = PrinterInfo.GetStatus("Mutfak");
```

## Fişler

Satır başındaki etiket, satırın nasıl basılacağını söyler. Geri kalan her şey bildiğiniz HTML'dir ve ikisi serbestçe karıştırılabilir.

| Etiket | Ne yapar |
|---|---|
| `<L>` `<C>` `<R>` | Sola, ortaya, sağa. `<L>Toplam<R>12,50` ikisini aynı satıra koyar. |
| `<C11>` `<L10>` `<R01>` | Büyük yazı. İlk rakam yüksekliği, ikincisi genişliği artırır. `<L>Toplam<R11>12,50` satırında yalnızca tutar büyük basılır. |
| `<T>` | Kalın satır. `<EB>` kalın yazıyı açar, `<DB>` kapatır; birden çok satırda da geçerlidir. |
| `<F>=` | Satırı bir desenle doldurur. |
| `<J:L,R,R>a \| b \| c` | Sütunlar. Alt alta gelen satırlar aynı genişlikleri paylaşır, harfler sütunları hizalar. |
| `<BX>` | Kutu içinde yazı. |
| `<ascii>` | Karakterlerden oluşan dev harfler. |
| `<QR w:150 ecc:M>metin` | Karekod (QR). `ecc` hata düzeltme düzeyidir: `L`, `M`, `Q` veya `H`. |
| `<BARCODE:EAN13 w:200 h:60>veri` | Barkod: `CODE128`, `CODE93`, `CODE39`, `EAN13`, `EAN8`, `UPCA`, `UPCE`, `ITF`, `CODABAR`, `PDF417`, `DATAMATRIX`, `AZTEC`. `text:0` alttaki rakamları gizler. |
| `<picture w:200>yol` | Dosyadan, web adresinden veya `data:` URI'sinden resim. |
| `<CUT>` | Kağıdı keser. Devamı yeni bir fiştir. |
| `<CASHDRAWER>` | Baskıdan önce para çekmecesini açar. `<CASHDRAWER:2>` ikinci çekmeceyi açar. |
| `<BEEP:2>` `<FEED:3>` | İki kez öter, kağıdı üç satır ilerletir. |
| `<RAW:1B 70 00 19 FA>` | Yazıcıya bayt gönderir; yazıcının yapabildiği diğer her şey için. |

Ölçüler (`w`, `h`) CSS pikselidir. 80 mm kağıt yaklaşık 270, 58 mm kağıt yaklaşık 180 piksel genişliğindedir. Kodlar ve resimler hiçbir zaman kağıttan geniş olmaz, resimlerin en-boy oranı korunur.

**HTML ve CSS:** başlıklar, paragraflar, listeler, resimler, `colspan` ve `rowspan` kullanan tablolar; `<style>` içinde sınıflar, seçiciler, değişkenler ve `@media print`. Kenarlıklar, boşluklar, `flex`, `grid`, `float` ve sağdan sola yazı da çalışır. Bir öğenin içindeki karekodun veya barkodun kapanış etiketi olmalıdır: `<td><qr w:80>metin</qr></td>`. Resim ise orada `<img>` ile eklenir: `<td><img src="logo.png" width="80"></td>`. JavaScript kapsam dışıdır; bu bir tarayıcı değil, yazdırma katmanıdır.

Hatalı bir barkodun veya bulunamayan bir resmin yerine kısa bir not basılır, fişin geri kalanı her zamanki gibi çıkar.

## Şablonlar

`PrintOptions.Data` verildiğinde fiş bir şablona dönüşür. Veri; JSON metni, sözlük veya herhangi bir nesne olabilir.

| | |
|---|---|
| `{{customer.name}}` | Bir değer. İçinde ne olursa olsun fişin düzenini bozamaz. `{{{html}}}` değeri HTML olarak ekler. |
| `{{total:N2}}` `{{now:dd.MM.yyyy HH:mm}}` | Sayılar ve tarihler için [.NET biçimleri](https://learn.microsoft.com/dotnet/standard/base-types/formatting-types); `PrintOptions.Culture` diline göre yazılır. |
| `{{#each items}} … {{else}} … {{/each}}` | İçeriğini her öğe için tekrarlar; `else` boş liste içindir. İçeride `{{@number}}`, `{{@first}}`, `{{@last}}` ve listenin dışındaki bir değer için `{{../table}}` kullanılabilir. |
| `{{#if paid}} … {{else if total > 100}} … {{else}} … {{/if}}` | Seçim. `==`, `!=`, `<`, `<=`, `>=` ve `{{#unless paid}}` da çalışır. |
| `{{! not }}` | Açıklama. |

`{{#each items}}` gibi bir etiket satırda tek başınaysa boş satır bırakmaz. Hatalar satır ve sütun numarasıyla bildirilir.

## Yazıcılar

- **Sürücü veya ESC/POS.** Fişler Windows sürücüsüyle basılır; bu, kurulu her yazıcıyla çalışır. `Mode = PrintMode.EscPos` fişi doğrudan fiş yazıcılarının diliyle gönderir; kesme ve çekmece komutları da aynı yazdırma işinin içindedir. `tcp://` adresli yazıcılarda her zaman ESC/POS kullanılır.
- **Kağıt.** Genişlik sürücüden okunur. Sürücü yalnızca A4 gibi ofis kağıtlarını biliyorsa ve `tcp://` yazıcılarda 80 mm kabul edilir. `PaperWidth = 58` ile siz belirlersiniz.
- **Yazı boyutu.** 80 mm kağıda satır başına 42, 58 mm kağıda 32 karakter sığar. `CharactersPerLine` ile değiştirilir.
- **Çözünürlük.** ESC/POS için 203 dpi kabul edilir. Epson TM-T88 gibi yazıcılarda `Dpi = 180` yazın.
- **Diğerleri:** `Copies`, `CutPaper`, `OpenCashDrawer`, `Culture`, `FontFamily`, `FontSize`, `JobName`, `AllowedImages` ve resim yolları için `BaseDirectory`.

## Uygulama

[Son sürümü indirin](https://github.com/BeratARPA/HTML-Thermal-Printer/releases/latest), klasöre çıkarın ve `PrintHTML.exe` dosyasını çalıştırın. Windows 10 ve 11'de başka bir şey gerekmez. Program imzalı olmadığı için Windows ilk açılışta uyarabilir; önce *Ek bilgi*'yi, sonra *Yine de çalıştır*'ı seçin.

![Tasarım ekranı](https://raw.githubusercontent.com/BeratARPA/HTML-Thermal-Printer/master/Images/designer.tr.png)

Önizleme siz yazdıkça güncellenir. *Örnekler* menüsünde etiket rehberi ve kullanıma hazır fişler vardır, *Ekle* menüsü imlecin olduğu yere etiket ekler. Dosyayı kendi düzenleyicinizde de açık tutabilirsiniz; orada her kaydettiğinizde önizleme yenilenir.

### Komut satırı

```bat
PrintHTML fis.html --printer "Mutfak"
PrintHTML fis.html --data siparis.json --printer tcp://192.168.1.50 --cut
PrintHTML fis.html --output fis.png --width 58
type fis.html | PrintHTML - --copies 2
```

Ekranda hiçbir şey açılmaz. `{{now}}` gibi yer tutucular `--data` olmadan da çalışır. Çıkış kodu, fiş yazıcıya iletildiyse 0, yazdırma başarısız olduysa 1, komut hatalıysa 2'dir. `PrintHTML --help` bütün seçenekleri gösterir.

Komut istemi bu tür programları beklemez. Sonraki adımda çıkış kodu gerekiyorsa `start /wait PrintHTML …` yazın; toplu iş dosyaları (`.bat`) kendiliğinden bekler.

### Yazdırma servisi

Bir web sayfasının veya aynı bilgisayardaki başka bir programın, pencere açmadan yazdırmasını sağlar:

```bat
PrintHTML --serve --printer "Mutfak" --allow https://pos.example.com
```

```js
await fetch("http://localhost:9123/print", {
  method: "POST",
  headers: { "Content-Type": "application/json" },
  body: JSON.stringify({ content: "<C11>{{shop}}\n<CUT>", data: { shop: "KÖŞE KAFE" } })
});
```

| | |
|---|---|
| `POST /print` | Yazdırır; yanıtı `{"ok":true}` veya `{"ok":false,"error":"…"}` olur. |
| `POST /preview` | PNG resmi döndürür. |
| `GET /printers` | Yazıcıların adları ve durumları. |

JSON içinde `content` ve `data` dışında `printer`, `paperWidth`, `charactersPerLine`, `copies`, `mode` (`driver` veya `escpos`), `dpi`, `cutPaper`, `openCashDrawer`, `culture` ve `jobName` de bulunabilir. `printer`, Windows'ta kurulu bir yazıcının adıdır; `tcp://` adresi yalnızca servisin kendi yazıcısıysa geçerlidir. Fiş düz metin veya HTML olarak da gönderilebilir; o zaman bu adlar adrese yazılır: `/print?printer=Mutfak&copies=2`.

- Servise yalnızca bu bilgisayardan ulaşılır. `localhost` adresindeki sayfalar yazdırabilir; diğer her sayfa `--allow` ile belirtilmelidir.
- `--token <metin>` programlardan parola ister: `Authorization: Bearer <metin>`.
- Bu yolla gelen fişler bilgisayardaki dosyaları okuyamaz.
- Chrome ve Edge, internetteki bir sayfanın bu bilgisayara ulaşıp ulaşamayacağını kullanıcıya bir kez sorar.
- Saatin yanındaki simge servisin çalıştığını gösterir; menüsünden Windows ile birlikte başlatılması seçilebilir. Simgeye çift tıklayınca pencere açılır; orada seçilen yazıcı ve kağıt, servis için de geçerlidir.
- Komutta yazılmayanlar uygulamanın ayarlarından alınır: port, parola ve izin verilen sayfalar; `--printer` yoksa yazıcı ve kağıdı da.
- `data` gönderilmezse içerik olduğu gibi basılır. İçinde `{{now}}` gibi yer tutucular varsa `"data": {}` gönderin.
- Metni UTF-8 olarak gönderin. Windows PowerShell 5 bunu yalnızca `-ContentType "application/json; charset=utf-8"` ile yapar.

## Bilmekte fayda var

- Karakterlerle hizalanan sütunlar, bütün harfleri eşit genişlikte olan bir yazı tipi ister. Varsayılan yazı tipi Consolas'tır.
- Termal kağıtta yalnızca siyah ve beyaz vardır. ESC/POS, resimleri ince noktalarla basar, ama `#999` renginden açık yazılar ve çizgiler kaybolur.
- `PrintAsync` arka planda basar. Programınız kapanmadan önce bitmesini bekleyin.
- Başkalarının yazdığı içeriği mi basıyorsunuz? `AllowedImages = ImageSources.DataUri` ile bu içerik dosya okuyamaz ve ağınızdaki adreslere istek gönderemez.

## 1.x sürümünden geçiş

`DoPrint`, `GeneratePreview` ve fişleriniz çalışmaya devam eder. Birkaç fark [değişiklik listesinde](https://github.com/BeratARPA/HTML-Thermal-Printer/blob/master/CHANGELOG.md#upgrading-from-1x) yazılıdır (İngilizce).

## Derleme

```bash
dotnet build -c Release
dotnet test -c Release
```

.NET 10 SDK veya Visual Studio 2026 gerekir; Visual Studio 2022 bu projeyi derleyemez. Windows 10 ve 11 yüklü bütün bilgisayarlarda çalışan uygulama `PrintHTML/bin/Release/net471` klasöründe oluşur. Kodun düzeni ve yeni sürüm yayınlama adımları [CONTRIBUTING.md](https://github.com/BeratARPA/HTML-Thermal-Printer/blob/master/CONTRIBUTING.md) dosyasındadır (İngilizce).

Bir fiş yanlış mı basılıyor? Fişi ve yazıcının adını yazarak [bildirin](https://github.com/BeratARPA/HTML-Thermal-Printer/issues/new/choose); Türkçe yazabilirsiniz.

## Lisans

[MIT](https://github.com/BeratARPA/HTML-Thermal-Printer/blob/master/LICENSE.txt). Barkodlar [ZXing.Net](https://github.com/micjahn/ZXing.Net) ile üretilir; `<ascii>`, FIGlet'in "Standard" yazı tipini kullanır. Kütüphaneyi içeren bir programla birlikte bu lisansların metinleri de verilmelidir: [LICENSE.txt](https://github.com/BeratARPA/HTML-Thermal-Printer/blob/master/LICENSE.txt) ve [THIRD-PARTY-NOTICES.txt](https://github.com/BeratARPA/HTML-Thermal-Printer/blob/master/THIRD-PARTY-NOTICES.txt).
