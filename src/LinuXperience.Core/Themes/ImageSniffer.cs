namespace LinuXperience.Core.Themes;

public sealed record ImageCheck(bool Valid, int Width, int Height, string? Problem)
{
    public static ImageCheck Bad(string problem) => new(false, 0, 0, problem);
}

public static class ImageSniffer
{
    public static readonly string[] AllowedExtensions = { ".jpg", ".jpeg", ".png", ".bmp" };

    /// <summary>Largest accepted wallpaper edge and pixel count. Keeps a decompression bomb from exhausting memory when the image is decoded.</summary>
    public const int MaxEdgePixels = 10000;
    public const long MaxPixels = 64_000_000;

    public static bool HasAllowedExtension(string fileName) =>
        AllowedExtensions.Contains(Path.GetExtension(fileName), StringComparer.OrdinalIgnoreCase);

    /// <summary>Checks the file signature (JPEG, PNG or BMP) so a renamed non-image is never used as a wallpaper.</summary>
    public static bool LooksLikeImage(ReadOnlySpan<byte> h)
    {
        if (h.Length >= 3 && h[0] == 0xFF && h[1] == 0xD8 && h[2] == 0xFF) return true;
        if (h.Length >= 8 && h[0] == 0x89 && h[1] == 0x50 && h[2] == 0x4E && h[3] == 0x47 &&
            h[4] == 0x0D && h[5] == 0x0A && h[6] == 0x1A && h[7] == 0x0A) return true;
        if (h.Length >= 2 && h[0] == (byte)'B' && h[1] == (byte)'M') return true;
        return false;
    }

    public static bool FileLooksLikeImage(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            Span<byte> buf = stackalloc byte[8];
            var n = fs.Read(buf);
            return LooksLikeImage(buf[..n]);
        }
        catch { return false; }
    }

    /// <summary>
    /// Strict check used on imported packages: the signature must match the file's extension, the size must be readable from the header,
    /// and it must stay within <see cref="MaxEdgePixels"/> / <see cref="MaxPixels"/>. This reads headers only; it never decodes the picture.
    /// </summary>
    public static ImageCheck Inspect(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            return Inspect(fs, Path.GetExtension(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ImageCheck.Bad("The image could not be read."); }
    }

    public static ImageCheck Inspect(Stream s, string extension)
    {
        var ext = extension.ToLowerInvariant();
        var head = new byte[8];
        var n = s.Read(head, 0, head.Length);
        s.Position = 0;
        if (!LooksLikeImage(head.AsSpan(0, n))) return ImageCheck.Bad("The file is not a JPEG, PNG or BMP image.");

        var isJpeg = n >= 3 && head[0] == 0xFF && head[1] == 0xD8;
        var isPng = n >= 8 && head[0] == 0x89 && head[1] == 0x50;
        var isBmp = n >= 2 && head[0] == (byte)'B' && head[1] == (byte)'M';
        if ((ext is ".jpg" or ".jpeg" && !isJpeg) || (ext == ".png" && !isPng) || (ext == ".bmp" && !isBmp))
            return ImageCheck.Bad("The file contents do not match its extension.");

        (int W, int H)? size = isJpeg ? ReadJpeg(s) : isPng ? ReadPng(s) : ReadBmp(s);
        if (size is null) return ImageCheck.Bad("The image header is damaged, so its size could not be read.");
        var (w, h) = size.Value;
        if (w <= 0 || h <= 0) return ImageCheck.Bad("The image has no size.");
        if (w > MaxEdgePixels || h > MaxEdgePixels || (long)w * h > MaxPixels)
            return ImageCheck.Bad($"The image is {w}x{h} pixels; the limit is {MaxEdgePixels} pixels per side and {MaxPixels / 1_000_000} megapixels.");
        return new ImageCheck(true, w, h, null);
    }

    private static (int, int)? ReadPng(Stream s)
    {
        var b = new byte[24];
        if (s.Read(b, 0, 24) < 24) return null;
        if (b[12] != 'I' || b[13] != 'H' || b[14] != 'D' || b[15] != 'R') return null;
        long w = (uint)(b[16] << 24 | b[17] << 16 | b[18] << 8 | b[19]);
        long h = (uint)(b[20] << 24 | b[21] << 16 | b[22] << 8 | b[23]);
        return w > int.MaxValue || h > int.MaxValue ? (int.MaxValue, int.MaxValue) : ((int)w, (int)h);
    }

    private static (int, int)? ReadBmp(Stream s)
    {
        var b = new byte[26];
        if (s.Read(b, 0, 26) < 26) return null;
        var dib = BitConverter.ToInt32(b, 14);
        if (dib == 12) return (BitConverter.ToUInt16(b, 18), BitConverter.ToUInt16(b, 20));
        if (dib < 40 || dib > 256) return null;
        var w = BitConverter.ToInt32(b, 18);
        var h = BitConverter.ToInt32(b, 22);
        return (Math.Abs((long)w) > int.MaxValue ? int.MaxValue : Math.Abs(w), h == int.MinValue ? int.MaxValue : Math.Abs(h));
    }

    private static (int, int)? ReadJpeg(Stream s)
    {
        s.Position = 2;                                   // after FF D8
        var buf = new byte[4];
        for (var segments = 0; segments < 512; segments++)
        {
            int b;
            do { b = s.ReadByte(); } while (b != -1 && b != 0xFF);
            if (b == -1) return null;
            int marker;
            do { marker = s.ReadByte(); } while (marker == 0xFF);
            if (marker == -1) return null;
            if (marker is 0x01 or (>= 0xD0 and <= 0xD8)) continue;       // markers without a length
            if (marker == 0xD9 || marker == 0xDA) return null;           // end of image / start of scan before any frame header
            if (s.Read(buf, 0, 2) < 2) return null;
            var len = buf[0] << 8 | buf[1];
            if (len < 2) return null;
            var isFrame = marker is >= 0xC0 and <= 0xCF && marker is not (0xC4 or 0xC8 or 0xCC);
            if (isFrame)
            {
                var f = new byte[5];
                if (len < 7 || s.Read(f, 0, 5) < 5) return null;
                return (f[3] << 8 | f[4], f[1] << 8 | f[2]);              // width, height
            }
            s.Seek(len - 2, SeekOrigin.Current);
        }
        return null;
    }
}
