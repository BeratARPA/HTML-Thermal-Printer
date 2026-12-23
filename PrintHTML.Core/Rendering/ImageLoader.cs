using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using PrintHTML.Core.Services;

namespace PrintHTML.Core.Rendering
{
    /// <summary>
    /// Loads the images of a receipt from files, data URIs and the web.
    /// Every receipt needs its own loader, because the total size of the images is limited.
    /// </summary>
    internal sealed class ImageLoader
    {
        /// <summary>Largest file or download.</summary>
        private const int MaxBytes = 20 * 1024 * 1024;

        /// <summary>Images with more pixels than this in one line are reduced. No receipt printer prints more.</summary>
        private const int MaxWidth = 1700;

        /// <summary>Longest side of a JPEG image. Only damaged or hostile files claim more, and they can crash native code (seen in Wine).</summary>
        private const int MaxSide = 65535;

        /// <summary>For all images of a receipt together, 400 MB in memory. As a file, a plain image can be a thousand times smaller than that.</summary>
        private const double MaxPixels = 100e6;

        private static readonly ImageCache Cache = new ImageCache();

        private static readonly Lazy<HttpClient> Client = new Lazy<HttpClient>(() =>
        {
            var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) { MaxResponseContentBufferSize = MaxBytes };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("PrintHTML"); // some servers refuse requests without a name
            return client;
        });

        private readonly Dictionary<string, (BitmapSource? Image, string? Error)> _loaded = new Dictionary<string, (BitmapSource?, string?)>();
        private readonly string _baseDirectory;
        private readonly ImageSources _allowed;
        private double _pixels; // decoded so far

        /// <param name="baseDirectory">Folder that relative paths start from; the current folder when empty.</param>
        public ImageLoader(string? baseDirectory = null, ImageSources allowed = ImageSources.All)
        {
            _baseDirectory = baseDirectory ?? "";
            _allowed = allowed;
        }

        /// <summary>Time limit for an image from the web.</summary>
        public TimeSpan WebTimeout { get; set; } = TimeSpan.FromSeconds(10);

        /// <summary>
        /// Returns the frozen image, or null and the reason when it cannot be used. Never throws, and loads every source only once.
        /// The reason is a complete notice, for example "Image not found: logo.png".
        /// </summary>
        public BitmapSource? Load(string? source, out string? error)
        {
            string address = (source ?? "").Trim().Trim('"', '\'').Trim();
            if (!_loaded.TryGetValue(address, out (BitmapSource? Image, string? Error) result))
            {
                result.Image = LoadNow(address, out result.Error);
                _loaded.Add(address, result);
            }
            error = result.Error;
            return result.Image;
        }

        private BitmapSource? LoadNow(string address, out string? error)
        {
            if (address.Length == 0)
            {
                error = "Image without a source";
                return null;
            }

            BitmapSource? image = null;
            string? problem;
            try
            {
                image = Find(address, out problem);
            }
            catch (Exception) // damaged or locked files, unknown formats, impossible paths
            {
                problem = "not readable";
            }
            error = problem == null ? null : "Image " + problem + ": " + NameOf(address);
            return image;
        }

        private BitmapSource? Find(string address, out string? problem)
        {
            ImageSources kind = IsData(address) ? ImageSources.DataUri : IsWeb(address) ? ImageSources.Web : ImageSources.LocalFiles;
            // This comes before everything else, also the cache. Only looking for a file on another computer would send it the user's credentials.
            if ((_allowed & kind) == 0)
            {
                problem = "not allowed";
                return null;
            }
            if (_pixels > MaxPixels)
            {
                problem = "not loaded (too many large images)";
                return null;
            }
            if (kind == ImageSources.DataUri) return Decode(ReadDataUri(address), out problem);

            byte[]? data = null;
            string key = address;
            if (kind == ImageSources.LocalFiles)
            {
                var file = new FileInfo(Path.Combine(_baseDirectory, HasPrefix(address, "file:") ? new Uri(address).LocalPath : address));
                problem = !file.Exists || file.Length == 0 ? "not found" // devices such as CON have no length, and reading them can block
                    : file.Length > MaxBytes ? "too large" : null;
                if (problem != null) return null;
                data = File.ReadAllBytes(file.FullName);
                key = ContentKey(data);
            }

            if (Cache.TryGet(key, out BitmapSource? image, out problem)) return image;
            bool reusable = true;
            image = data != null ? Decode(data, out problem) : Download(address, out problem, out reusable);
            if (reusable) Cache.Add(key, image, problem);
            return image;
        }

        /// <summary>
        /// Name, size and time of a file are not enough. Many programs write a new picture with the same name for every receipt, BMP files
        /// are equally long when the pictures are equally large, and on some drives the time only changes every two seconds.
        /// </summary>
        private static string ContentKey(byte[] data)
        {
#if NETFRAMEWORK
            using var algorithm = new SHA256Cng(); // the default one refuses to work on computers that only allow certified algorithms
#else
            using var algorithm = SHA256.Create();
#endif
            return Convert.ToBase64String(algorithm.ComputeHash(data));
        }

        private static bool IsData(string address) => HasPrefix(address, "data:");

        private static bool IsWeb(string address) => HasPrefix(address, "http://") || HasPrefix(address, "https://");

        private static bool HasPrefix(string address, string prefix) => address.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);

        /// <summary>The last part of the address, short enough for a receipt.</summary>
        private static string NameOf(string address)
        {
            if (IsData(address)) return "data URI";
            string name = (IsWeb(address) ? address.Split('?')[0] : address).TrimEnd('/', '\\');
            name = name.Substring(name.LastIndexOfAny(new[] { '/', '\\' }) + 1);
            return name.Length <= 40 ? name : name.Substring(0, 37) + "...";
        }

        /// <summary>Reads <c>data:image/png;base64,iVBOR...</c> or the form that writes special bytes as <c>%89</c>.</summary>
        private static byte[] ReadDataUri(string uri)
        {
            int comma = uri.IndexOf(',');
            // The decoder is made for web forms and would turn plus signs into blanks.
            byte[] body = Encoding.ASCII.GetBytes(uri.Substring(comma + 1).Replace("+", "%2B"));
            body = WebUtility.UrlDecodeToBytes(body, 0, body.Length);
            return uri.Substring(0, comma).EndsWith(";base64", StringComparison.OrdinalIgnoreCase)
                ? Convert.FromBase64String(Encoding.ASCII.GetString(body))
                : body;
        }

        /// <summary>Failures are returned here and not thrown, so that they are remembered and the server is not asked again at once.</summary>
        private BitmapSource? Download(string url, out string? problem, out bool reusable)
        {
            reusable = true;
            string server = "";
            try
            {
                var address = new Uri(url);
                server = address.Authority;
                // A server that was too slow is left alone for a while. A dead one would cost the time limit for each of its images.
                if (Cache.TryGet(server, out _, out problem)) return null;

                // The request runs on a pool thread. On a UI thread it would have to continue on the very thread that waits for it here.
                Task<(HttpResponseMessage, bool)> request = Task.Run(() => RequestAsync(address, WebTimeout));
                if (!request.Wait(WebTimeout + TimeSpan.FromSeconds(1))) throw new OperationCanceledException();
                (HttpResponseMessage answer, bool isReusable) = request.Result;
                using HttpResponseMessage response = answer;
                if (response.IsSuccessStatusCode)
                {
                    BitmapSource? image = Decode(response.Content.ReadAsByteArrayAsync().Result, out problem);
                    reusable = image == null || isReusable;
                    return image;
                }
                problem = "not loaded (HTTP " + (int)response.StatusCode + ")";
            }
            catch (Exception ex) when (ex.GetBaseException() is OperationCanceledException)
            {
                problem = "not loaded";
                Cache.Add(server, null, problem);
            }
            catch (Exception ex)
            {
                problem = ex is AggregateException or UriFormatException ? "not loaded" : "not readable";
            }
            return null;
        }

        /// <summary>
        /// Programs can offer a new picture for every receipt under the same address, for example a payment code, and the next receipt must not
        /// show the old one. So the same rules as in browsers apply: the server tells how long its answer is valid. If it only tells when the
        /// file was changed, a tenth of the time since then counts. A redirect without rules counts once, unless the address has moved for good.
        /// </summary>
        private static bool IsReusable(HttpResponseMessage response)
        {
            CacheControlHeaderValue rules = response.Headers.CacheControl ?? new CacheControlHeaderValue();
            if (rules.NoStore || rules.NoCache) return false;
            DateTimeOffset now = response.Headers.Date ?? DateTimeOffset.UtcNow;
            HttpContentHeaders content = response.Content.Headers;
            TimeSpan valid = rules.MaxAge
                ?? (content.Contains("Expires") ? (content.Expires ?? now) - now // "Expires: 0" is no date and means: not at all
                : (int)response.StatusCode is 301 or 308 ? TimeSpan.MaxValue
                : !response.IsSuccessStatusCode ? TimeSpan.Zero
                : TimeSpan.FromTicks((now - (content.LastModified ?? now)).Ticks / 10));
            return valid >= ImageCache.Lifetime;
        }

        /// <summary>Follows redirects. The picture can only be used again when all of them lead to the same place the next time.</summary>
        private static async Task<(HttpResponseMessage Response, bool IsReusable)> RequestAsync(Uri address, TimeSpan timeout)
        {
            using var stop = new CancellationTokenSource(timeout);
            bool isReusable = true;
            for (int redirects = 0; ; redirects++)
            {
                HttpResponseMessage response = await Client.Value.GetAsync(address, stop.Token).ConfigureAwait(false);
                isReusable &= IsReusable(response);
                // The automatic redirection of HttpClient would also follow addresses that are neither http nor https.
                Uri? next = response.Headers.Location == null ? null : new Uri(address, response.Headers.Location);
                if ((int)response.StatusCode / 100 != 3 || next == null || !IsWeb(next.AbsoluteUri) || redirects == 10) return (response, isReusable);
                response.Dispose();
                address = next;
            }
        }

        private BitmapSource? Decode(byte[] data, out string? problem)
        {
            // WPF keeps the stream as long as the image. Closed, a BufferedStream lets go of the file, which can be much larger than the image.
            using var stream = new BufferedStream(new MemoryStream(data));

            // A small file can hold an image of many gigabytes. The size stands at its beginning and can be read without decoding the pixels.
            BitmapFrame header = BitmapDecoder.Create(stream,
                BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None).Frames[0];
            int width = header.PixelWidth, height = header.PixelHeight; // negative when they are too large for an int
            double reduction = Math.Min(1, (double)MaxWidth / width);
            double original = (double)width * height, reduced = original * reduction * reduction;
            if (Math.Min(width, height) < 1 || Math.Max(width, height) > MaxSide || original > MaxPixels || reduced > ImageCache.MaxPixels)
            {
                problem = "too large";
                return null;
            }
            _pixels += reduced;

            stream.Position = 0;
            var image = new BitmapImage();
            image.BeginInit();
            image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile; // damaged profiles are common and would make the image unreadable
            image.CacheOption = BitmapCacheOption.OnLoad;
            if (reduction < 1) image.DecodePixelWidth = MaxWidth;
            image.StreamSource = stream;
            image.EndInit();
            image.Freeze();
            problem = null;
            return image;
        }
    }
}
