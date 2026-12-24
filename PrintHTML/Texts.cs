using System.Globalization;
using PrintHTML.Core.Helpers;

namespace PrintHTML
{
    /// <summary>All texts of the windows: Turkish when Windows is Turkish, otherwise English.</summary>
    public static class Texts
    {
        public static bool IsTurkish { get; } = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "tr";

        private static string T(string english, string turkish) => IsTurkish ? turkish : english;

        // Files
        public static string Open => T("Open", "Aç");
        public static string OpenTip => T("Open a receipt (Ctrl+O)", "Fiş dosyası aç (Ctrl+O)");
        public static string Save => T("Save", "Kaydet");
        public static string SaveTip => T("Save the receipt (Ctrl+S)", "Fişi kaydet (Ctrl+S)");
        public static string Samples => T("Samples", "Örnekler");
        public static string SamplesTip => T("Start with a finished receipt", "Hazır bir fişle başla");
        public static string EmptyReceipt => T("Empty receipt", "Boş fiş");
        public static string ReceiptFiles => T("Receipts", "Fişler");
        public static string DataFiles => T("Data", "Veriler");
        public static string Pictures => T("Pictures", "Resimler");
        public static string AllFiles => T("All files", "Tüm dosyalar");
        public static string SaveChanges(string name) => T($"Save the changes first?\n\n{name}", $"Değişiklikler önce kaydedilsin mi?\n\n{name}");
        public static string OverwriteNewer(string file)
            => T($"Another program has changed {file} meanwhile. Overwrite it?", $"{file} bu arada başka bir program tarafından değiştirildi. Üzerine yazılsın mı?");
        public static string NotSaved(string reason)
            => T($"The file could not be saved. Please choose another name or place.\n\n{reason}", $"Dosya kaydedilemedi. Lütfen başka bir ad veya yer seçin.\n\n{reason}");
        public static string Saved(string file) => T($"Saved: {file}", $"Kaydedildi: {file}");

        // Insert
        public static string Insert => T("Insert", "Ekle");
        public static string InsertTip => T("Insert a tag at the cursor", "İmlecin olduğu yere etiket ekle");
        public static string InsertLine => T("Aligned line", "Hizalı satır");
        public static string InsertPrice => T("Text and price on one line", "Aynı satırda yazı ve tutar");
        public static string InsertTitle => T("Bold line", "Kalın satır");
        public static string InsertBig => T("Large text", "Büyük yazı");
        public static string InsertColumns => T("Columns", "Sütunlar");
        public static string InsertRule => T("Line across the paper", "Boydan boya çizgi");
        public static string InsertBox => T("Text in a box", "Kutu içinde yazı");
        public static string InsertArt => T("Huge letters", "Dev harfler");
        public static string InsertQr => T("QR code", "Karekod");
        public static string InsertBarcode => T("Barcode", "Barkod");
        public static string InsertPicture => T("Picture...", "Resim...");
        public static string InsertCut => T("Cut the paper", "Kağıdı kes");
        public static string InsertDrawer => T("Open the cash drawer", "Para çekmecesini aç");
        public static string InsertBeep => T("Beep", "Sesli uyarı");
        public static string InsertFeed => T("Empty lines", "Boş satırlar");
        public static string InsertValue => T("Value from the data", "Veriden değer");
        public static string InsertLoop => T("Repeat for every item", "Her kalem için tekrarla");
        public static string InsertCondition => T("Only if there is a value", "Yalnızca değer varsa");
        public static string InsertNow => T("Date and time", "Tarih ve saat");
        public static string SampleLeft => T("Total", "Toplam");
        public static string SampleTitle => T("Title", "Başlık");
        public static string SampleColumns => T("Product | Qty | Amount", "Ürün | Adet | Tutar");
        public static string SampleProduct => T("Coffee", "Kahve");
        public static string SampleBox => T("Thank you", "Teşekkürler");

        // Export
        public static string Export => T("Export", "Dışa aktar");
        public static string ExportTip => T("Save or copy the finished receipt", "Hazır fişi kaydet veya kopyala");
        public static string ExportPng => T("Picture (PNG)...", "Resim (PNG)...");
        public static string ExportCommands => T("ESC/POS commands...", "ESC/POS komutları...");
        public static string CopyPicture => T("Copy as picture", "Resim olarak kopyala");
        public static string CopyCommandLine => T("Copy command line", "Komut satırını kopyala");
        public static string Copied => T("Copied to the clipboard", "Panoya kopyalandı");
        public static string SaveFileFirst => T("Save the receipt and its data as files first; the command line needs their names.", "Önce fişi ve verisini dosya olarak kaydedin; komut satırına dosya adları gerekiyor.");

        // Editor and paper
        public static string Receipt => T("Receipt", "Fiş");
        public static string Data => T("Data (JSON)", "Veri (JSON)");
        public static string DataHint => T(
            "Values for {{placeholders}} in the receipt, for example:\n\n{ \"customer\": \"Ada\", \"total\": 42.50 }\n\nand in the receipt:\n\n<L>{{customer}}<R>{{total:N2}}",
            "Fişteki {{yer tutucular}} için değerler, örneğin:\n\n{ \"musteri\": \"Ada\", \"toplam\": 42.50 }\n\nfişte ise:\n\n<L>{{musteri}}<R>{{toplam:N2}}");
        public static string PaperSize(double width, double height)
            => width.ToString("0", CultureInfo.CurrentCulture) + " × " + height.ToString("0", CultureInfo.CurrentCulture) + " mm";
        public static string ZoomTip => T("Zoom (Ctrl + mouse wheel). Click for 100 %.", "Yakınlaştırma (Ctrl + fare tekerleği). %100 için tıklayın.");
        public static string ZoomIn => T("Larger", "Büyüt");
        public static string ZoomOut => T("Smaller", "Küçült");
        public static string Position(int line, int column) => T($"Line {line}, column {column}", $"Satır {line}, sütun {column}");

        // Printing
        public static string Printer => T("Printer", "Yazıcı");
        public static string PrinterTip => T(
            "An installed printer, or the address of a network printer such as tcp://192.168.1.50:9100. Empty = default printer.",
            "Kurulu bir yazıcı veya tcp://192.168.1.50:9100 gibi bir ağ yazıcısı adresi. Boş = varsayılan yazıcı.");
        public static string RefreshTip => T("Look for printers again (F5)", "Yazıcıları yeniden ara (F5)");
        public static string Paper => T("Paper (mm)", "Kağıt (mm)");
        public static string PaperTip => T("Width of the paper roll. Empty = as set in the printer.", "Kağıt rulosunun genişliği. Boş = yazıcıda ayarlı olan.");
        public static string Characters => T("Characters", "Karakter");
        public static string CharactersTip => T("Characters on one line; decides the font size. Empty = automatic (58 mm: 32, 80 mm: 42).", "Bir satırdaki karakter sayısı; yazı boyutunu belirler. Boş = otomatik (58 mm: 32, 80 mm: 42).");
        public static string Automatic => T("auto", "oto");
        public static string Copies => T("Copies", "Kopya");
        public static string EscPosTip => T(
            "Send ESC/POS commands directly instead of using the printer driver. Usually faster; cut, drawer and beep always work.",
            "Yazıcı sürücüsü yerine doğrudan ESC/POS komutu gönderir. Genellikle daha hızlıdır; kesme, çekmece ve ses her zaman çalışır.");
        public static string Cut => T("Cut paper", "Kağıdı kes");
        public static string CutTip => T("Cut the paper at the end of the receipt", "Fişin sonunda kağıdı keser");
        public static string Print => T("Print", "Yazdır");
        public static string PrintTip => T("Print (Ctrl+P)", "Yazdır (Ctrl+P)");
        public static string Printing => T("Printing...", "Yazdırılıyor...");
        public static string DefaultPrinter => T("the default printer", "varsayılan yazıcı");
        public static string Printed(string printer, double seconds)
            => T($"Printed on {printer} ({seconds:0.0} s)", $"Yazdırıldı: {printer} ({seconds:0.0} sn)");
        public static string NothingToPrint => T("The receipt is empty.", "Fiş boş.");
        public static string WrongPaper => T("The paper width must be a number between 20 and 400.", "Kağıt genişliği 20 ile 400 arasında bir sayı olmalı.");
        public static string WrongCharacters => T("The characters per line must be a whole number between 10 and 500.", "Satırdaki karakter sayısı 10 ile 500 arasında bir tam sayı olmalı.");
        public static string WrongCopies => T("The number of copies must be a whole number between 1 and 1000.", "Kopya sayısı 1 ile 1000 arasında bir tam sayı olmalı.");
        public static string SomethingWentWrong(string reason) => T($"Something went wrong: {reason}", $"Bir şeyler ters gitti: {reason}");
        public static string Ready => T("Ready", "Hazır");

        // Service
        public static string Service => T("Print service", "Yazdırma servisi");
        public static string ServiceTip => T("Let web pages and programs on this computer print", "Bu bilgisayardaki web sayfaları ve programlar yazdırabilsin");
        public static string ServiceAbout => T(
            "Web pages and programs on this computer can print with one HTTP request, without a print dialog.",
            "Bu bilgisayardaki web sayfaları ve programlar, yazdırma penceresi açılmadan tek bir HTTP isteğiyle yazdırabilir.");
        public static string ServiceDefaults => T(
            "Requests that name no printer or paper use the ones chosen in the main window.",
            "Yazıcı veya kağıt belirtmeyen istekler ana pencerede seçili olanları kullanır.");
        public static string ServicePrinter(string printer) => T(
            $"Requests that name no printer use {printer}, as the command line of the service says.",
            $"Yazıcı belirtmeyen istekler, servisin komut satırında yazan {printer} yazıcısını kullanır.");
        public static string ServiceIsOff => T("The service is off", "Servis kapalı");
        public static string ServiceIsElsewhere(int port) => T(
            $"PrintHTML offers this service already at http://localhost:{port}. Control it with its icon next to the clock.",
            $"PrintHTML bu servisi http://localhost:{port} adresinde zaten sunuyor. Servisi saatin yanındaki simgesinden yönetebilirsiniz.");
        public static string ServiceIsOn(string address) => T($"Running at {address}", $"Çalışıyor: {address}");
        public static string ServiceGoesOn => T("The print service keeps running here.", "Yazdırma servisi burada çalışmaya devam ediyor.");
        public static string Port => "Port";
        public static string PortTaken(int port) => T(
            $"Another program uses port {port}. Choose another port.",
            $"{port} numaralı portu başka bir program kullanıyor. Başka bir port seçin.");
        public static string WrongPort => T("The port must be a number between 1 and 65535.", "Port 1 ile 65535 arasında bir sayı olmalı.");
        public static string Origins => T("Web pages that may print", "Yazdırabilen web sayfaları");
        public static string OriginsTip => T(
            "For example https://pos.example.com, one per line. Pages on this computer (localhost) may always print.",
            "Örneğin https://pos.example.com, her satıra bir adres. Bu bilgisayardaki sayfalar (localhost) her zaman yazdırabilir.");
        public static string Token => T("Password (optional)", "Parola (isteğe bağlı)");
        public static string TokenTip => T("Requests have to send it in the header X-Token", "İstekler bunu X-Token başlığında göndermek zorundadır");
        public static string StartWithWindows => T("Start with Windows", "Windows ile başlat");
        public static string Example => T("Example for a web page (JavaScript)", "Web sayfası için örnek (JavaScript)");
        public static string Copy => T("Copy", "Kopyala");
        public static string Start => T("Start", "Başlat");
        public static string Stop => T("Stop", "Durdur");
        public static string Close => T("Close", "Kapat");
        public static string OpenDesigner => T("Open PrintHTML", "PrintHTML'i aç");
        public static string CopyAddress => T("Copy address", "Adresi kopyala");
        public static string StopService => T("Stop service", "Servisi durdur");
        public static string PrintFailed(string printer) => printer.Length == 0 ? T("Printing failed", "Yazdırılamadı") : T($"Printing on {printer} failed", $"{printer} yazıcısında yazdırılamadı");

        /// <summary>The state of a printer in words.</summary>
        public static string Describe(PrinterStatus status)
        {
            if (!IsTurkish) return status.Text;
            (PrinterProblems Problem, string Text)[] texts =
            {
                (PrinterProblems.Unreachable, "ulaşılamıyor"), (PrinterProblems.Offline, "çevrimdışı"), (PrinterProblems.Paused, "duraklatıldı"),
                (PrinterProblems.PaperOut, "kağıt bitti"), (PrinterProblems.PaperLow, "kağıt azaldı"), (PrinterProblems.PaperJam, "kağıt sıkıştı"),
                (PrinterProblems.CoverOpen, "kapak açık"), (PrinterProblems.Error, "hata")
            };
            string result = "";
            foreach ((PrinterProblems problem, string text) in texts)
                if ((status.Problems & problem) != 0) result += (result.Length > 0 ? ", " : "") + text;
            return result.Length == 0 ? "Hazır" : char.ToUpper(result[0], CultureInfo.CurrentUICulture) + result.Substring(1);
        }
    }
}
