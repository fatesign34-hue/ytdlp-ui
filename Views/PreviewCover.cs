using System.Net.Http;
using System.Windows.Media.Imaging;

namespace IDM_UltraV3Pro.Views;

/// <summary>Untrusted metadata must not trigger arbitrary requests or WPF URI/file loading.</summary>
internal static class PreviewCover
{
    private const int MaxBytes = 3 * 1024 * 1024;
    private static readonly HttpClient Client = new(new HttpClientHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        UseDefaultCredentials = false
    })
    {
        MaxResponseContentBufferSize = MaxBytes,
        Timeout = TimeSpan.FromSeconds(6)
    };

    internal static bool IsAllowed(Uri url) =>
        url.IsAbsoluteUri && url.Scheme == Uri.UriSchemeHttps && url.IsDefaultPort
        && url.UserInfo.Length == 0
        && url.IdnHost is "i.ytimg.com" or "i1.ytimg.com" or "i2.ytimg.com" or "i3.ytimg.com" or "i4.ytimg.com"
            or "i.vimeocdn.com" or "i0.hdslb.com" or "i1.hdslb.com" or "i2.hdslb.com";

    internal static async Task<BitmapSource?> LoadAsync(string? address, CancellationToken token)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out Uri? uri) || !IsAllowed(uri))
        {
            return null;
        }

        try
        {
            using HttpResponseMessage response = await Client.GetAsync(uri, token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode ||
                response.Content.Headers.ContentType?.MediaType is not ("image/jpeg" or "image/png" or "image/webp"))
            {
                return null;
            }

            byte[] bytes = await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false);
            return await Task.Run(() => Decode(bytes), token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException
            or NotSupportedException or FormatException or ArgumentException or InvalidOperationException
            or System.Runtime.InteropServices.COMException)
        {
            System.Diagnostics.Debug.WriteLine($"Preview cover unavailable: {ex.GetType().Name}");
            return null;
        }
    }

    private static BitmapSource? Decode(byte[] bytes)
    {
        using MemoryStream stream = new(bytes, writable: false);
        var frame = BitmapFrame.Create(stream, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None);
        if (frame.PixelWidth is < 1 or > 4096 || frame.PixelHeight is < 1 or > 4096)
        {
            return null;
        }

        stream.Position = 0;
        BitmapImage image = new();
        image.BeginInit();
        image.StreamSource = stream;
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
        image.DecodePixelWidth = Math.Min(frame.PixelWidth, 384);
        image.EndInit();
        image.Freeze();
        return image;
    }
}
