using System;
using System.IO;
using System.Security.Cryptography;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Modules;

/// <summary>Decodes artwork bytes into a frozen, down-scaled image plus its accent colour (thread-safe, any thread).</summary>
public static class ArtDecoder
{
    public static bool TryDecode(byte[] bytes, out ImageSource? image, out Color accent)
    {
        image = null; accent = default;
        try
        {
            var bmp = new BitmapImage();
            using (var ms = new MemoryStream(bytes))
            {
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.DecodePixelWidth = 256;
                bmp.StreamSource = ms;
                bmp.EndInit();
            }
            bmp.Freeze();
            image = bmp;
            accent = ColorExtractor.Extract(bmp, Convert.ToHexString(SHA256.HashData(bytes)));
            return true;
        }
        catch (Exception ex) { Logger.Error("Artwork decode failed", ex); return false; }
    }
}
