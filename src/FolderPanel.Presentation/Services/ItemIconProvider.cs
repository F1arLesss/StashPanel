using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Extensions.Logging;

namespace FolderPanel.Presentation.Services;

/// <summary>
/// Resolves custom image icons, thumbnail previews for image/video files,
/// custom vector icons converted from the project's svg/ assets, and Windows shell icons.
/// </summary>
public sealed class ItemIconProvider
{
    private const uint ShgfiIcon = 0x000000100;
    private const uint ShgfiLargeIcon = 0x000000000;
    private const uint ShgfiUseFileAttributes = 0x000000010;
    private const uint FileAttributeNormal = 0x00000080;
    private const int ThumbnailDecodeSize = 96;

    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".webp", ".bmp", ".gif", ".tiff", ".tif", ".ico"
    };

    private static readonly HashSet<string> VideoExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4", ".mkv", ".avi", ".mov", ".wmv", ".webm", ".flv", ".m4v", ".mpg", ".mpeg", ".3gp"
    };

    private static readonly HashSet<string> DocumentExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".txt", ".md", ".doc", ".docx", ".pdf", ".rtf", ".odt", ".ods", ".odp",
        ".xls", ".xlsx", ".csv", ".ppt", ".pptx",
        ".json", ".xml", ".yaml", ".yml", ".toml", ".ini", ".cfg", ".conf", ".log",
        ".py", ".cs", ".js", ".ts", ".jsx", ".tsx", ".html", ".htm", ".css", ".scss",
        ".cpp", ".c", ".h", ".hpp", ".java", ".kt", ".go", ".rs", ".sql", ".sh", ".bat", ".ps1"
    };

    private readonly ILogger<ItemIconProvider> _logger;
    private readonly Dictionary<string, ImageSource> _iconCache = new(StringComparer.OrdinalIgnoreCase);

    private static readonly ImageSource DocumentVectorIcon = CreateDocumentsIcon();
    private static readonly ImageSource WindowsFolderVectorIcon = CreateWindowsFolderIcon();
    private static readonly ImageSource EmptyGroupVectorIcon = CreateEmptyGroupIcon();
    private static readonly DrawingGroup VideoFrameOverlayDrawing = CreateVideoFrameOverlay();

    public ItemIconProvider(ILogger<ItemIconProvider> logger)
    {
        _logger = logger;
    }

    public ImageSource? GetIcon(string sourcePath, string? customIconPath, bool isGroup = false)
    {
        if (!string.IsNullOrWhiteSpace(customIconPath) && File.Exists(customIconPath))
        {
            var customIcon = GetOrLoadThumbnail(customIconPath, "custom");
            if (customIcon is not null)
            {
                return customIcon;
            }
        }

        // Empty virtual folder (group) icon from svg/grupa.svg
        if (isGroup)
        {
            return EmptyGroupVectorIcon;
        }

        if (string.IsNullOrWhiteSpace(sourcePath))
        {
            return null;
        }

        // Windows filesystem folder icon from svg/file.svg
        if (Directory.Exists(sourcePath))
        {
            return WindowsFolderVectorIcon;
        }

        var extension = Path.GetExtension(sourcePath);

        // Video files: real Windows thumbnail preview behind svg/video.svg film frame overlay
        if (!string.IsNullOrEmpty(extension) && VideoExtensions.Contains(extension))
        {
            return GetOrCreateVideoCompositeIcon(sourcePath);
        }

        // Image files: cached lightweight thumbnail preview
        if (!string.IsNullOrEmpty(extension) && ImageExtensions.Contains(extension) && File.Exists(sourcePath))
        {
            var thumbnail = GetOrLoadThumbnail(sourcePath, "thumb");
            if (thumbnail is not null)
            {
                return thumbnail;
            }
        }

        // Text / document / code files: icon from svg/documents.svg
        if (!string.IsNullOrEmpty(extension) && DocumentExtensions.Contains(extension))
        {
            return DocumentVectorIcon;
        }

        // Everything else (apps, executables, shortcuts, games, etc.): native Windows shell icon
        var shellKey = $"shell::{sourcePath}";
        if (_iconCache.TryGetValue(shellKey, out var cachedShell))
        {
            return cachedShell;
        }

        var loaded = LoadShellIcon(sourcePath);
        if (loaded is not null)
        {
            _iconCache[shellKey] = loaded;
        }

        return loaded;
    }

    public void InvalidateCacheForPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        var keysToRemove = _iconCache.Keys
            .Where(k => k.Contains($"::{path}", StringComparison.OrdinalIgnoreCase))
            .ToList();

        foreach (var key in keysToRemove)
        {
            _iconCache.Remove(key);
        }
    }

    private ImageSource GetOrCreateVideoCompositeIcon(string videoPath)
    {
        var cacheKey = $"video::{videoPath}";
        try
        {
            if (File.Exists(videoPath))
            {
                cacheKey = $"video::{videoPath}::{File.GetLastWriteTimeUtc(videoPath).Ticks}";
            }
        }
        catch
        {
            // Keep basic cache key if timestamp cannot be read.
        }

        if (_iconCache.TryGetValue(cacheKey, out var cached))
        {
            return cached;
        }

        var thumbnail = File.Exists(videoPath) ? TryLoadShellThumbnail(videoPath, 96, 96) : null;
        var composite = new DrawingGroup();

        // Dark backing rounded rectangle behind frame
        composite.Children.Add(new GeometryDrawing(
            new SolidColorBrush(Color.FromRgb(0x18, 0x19, 0x1D)),
            null,
            new RectangleGeometry(new Rect(1, 7, 58, 46), 4, 4)));

        // Video frame thumbnail preview positioned inside the transparent film window (11, 8, 38, 44)
        if (thumbnail is not null)
        {
            var clipGroup = new DrawingGroup
            {
                ClipGeometry = new RectangleGeometry(new Rect(11, 8, 38, 44))
            };
            clipGroup.Children.Add(new ImageDrawing(thumbnail, new Rect(11, 8, 38, 44)));
            composite.Children.Add(clipGroup);
        }

        // svg/video.svg film frame & play button on top
        composite.Children.Add(VideoFrameOverlayDrawing);

        var image = new DrawingImage(composite);
        image.Freeze();
        _iconCache[cacheKey] = image;
        return image;
    }

    private ImageSource? GetOrLoadThumbnail(string imagePath, string cachePrefix)
    {
        try
        {
            var lastWriteTicks = File.GetLastWriteTimeUtc(imagePath).Ticks;
            var cacheKey = $"{cachePrefix}::{imagePath}::{lastWriteTicks}";
            if (_iconCache.TryGetValue(cacheKey, out var cached))
            {
                return cached;
            }

            var bitmap = LoadThumbnailBitmap(imagePath);
            if (bitmap is not null)
            {
                _iconCache[cacheKey] = bitmap;
                return bitmap;
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to access image file '{Path}' for thumbnail preview.", imagePath);
        }

        return null;
    }

    private ImageSource? LoadThumbnailBitmap(string imagePath)
    {
        try
        {
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            bitmap.DecodePixelWidth = ThumbnailDecodeSize;
            bitmap.UriSource = new Uri(imagePath, UriKind.Absolute);
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to decode image preview from '{Path}'. Falling back to shell icon.", imagePath);
            return null;
        }
    }

    private ImageSource? TryLoadShellThumbnail(string path, int width, int height)
    {
        try
        {
            var factoryGuid = new Guid("BCC18B79-BA16-442F-80C4-8A59C30C463B"); // IShellItemImageFactory
            var hr = SHCreateItemFromParsingName(path, IntPtr.Zero, ref factoryGuid, out var shellItemObj);
            if (hr != 0 || shellItemObj is not IShellItemImageFactory factory)
            {
                return null;
            }

            try
            {
                var size = new NativeSize { Width = width, Height = height };
                hr = factory.GetImage(size, Siigbf.ThumbnailOnly | Siigbf.ResizeToFit, out var hBitmap);
                if (hr != 0 || hBitmap == IntPtr.Zero)
                {
                    hr = factory.GetImage(size, Siigbf.ResizeToFit, out hBitmap);
                    if (hr != 0 || hBitmap == IntPtr.Zero)
                    {
                        return null;
                    }
                }

                try
                {
                    var bitmapSource = Imaging.CreateBitmapSourceFromHBitmap(
                        hBitmap,
                        IntPtr.Zero,
                        Int32Rect.Empty,
                        BitmapSizeOptions.FromEmptyOptions());
                    bitmapSource.Freeze();
                    return bitmapSource;
                }
                finally
                {
                    DeleteObject(hBitmap);
                }
            }
            finally
            {
                Marshal.ReleaseComObject(shellItemObj);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to extract video thumbnail for '{Path}'.", path);
            return null;
        }
    }

    private ImageSource? LoadShellIcon(string path)
    {
        try
        {
            var exists = File.Exists(path) || Directory.Exists(path);
            var flags = ShgfiIcon | ShgfiLargeIcon;
            uint attributes = 0;

            if (!exists)
            {
                flags |= ShgfiUseFileAttributes;
                attributes = FileAttributeNormal;
            }

            var info = new ShFileInfo();
            var result = SHGetFileInfo(path, attributes, ref info, (uint)Marshal.SizeOf<ShFileInfo>(), flags);
            if (result == IntPtr.Zero || info.hIcon == IntPtr.Zero)
            {
                return null;
            }

            try
            {
                var imageSource = Imaging.CreateBitmapSourceFromHIcon(
                    info.hIcon,
                    Int32Rect.Empty,
                    BitmapSizeOptions.FromEmptyOptions());
                imageSource.Freeze();
                return imageSource;
            }
            finally
            {
                DestroyIcon(info.hIcon);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to retrieve shell icon for '{Path}'.", path);
            return null;
        }
    }

    // Converted faithfully from svg/documents.svg
    private static ImageSource CreateDocumentsIcon()
    {
        var group = new DrawingGroup();

        group.Children.Add(new GeometryDrawing(
            new SolidColorBrush(Color.FromRgb(0x40, 0x86, 0xF4)),
            null,
            Geometry.Parse("M451 135 L346 105 L316 0 H106 C81.147 0 61 20.147 61 45 V467 C61 491.853 81.147 512 106 512 H406 C430.853 512 451 491.853 451 467 Z")));

        group.Children.Add(new GeometryDrawing(
            new SolidColorBrush(Color.FromRgb(0x41, 0x75, 0xDF)),
            null,
            Geometry.Parse("M451 135 V467 C451 491.853 430.853 512 406 512 H256 V0 H316 L346 105 Z")));

        group.Children.Add(new GeometryDrawing(
            new SolidColorBrush(Color.FromRgb(0x80, 0xAE, 0xF8)),
            null,
            Geometry.Parse("M451 135 H346 C329.5 135 316 121.5 316 105 V0 C319.9 0 323.8 1.5 326.499 4.501 L446.499 124.501 C449.5 127.2 451 131.1 451 135 Z")));

        var whiteLines = new GeometryGroup();
        whiteLines.Children.Add(Geometry.Parse("M346 241 H166 C157.709 241 151 234.291 151 226 C151 217.709 157.709 211 166 211 H346 C354.291 211 361 217.709 361 226 C361 234.291 354.291 241 346 241 Z"));
        whiteLines.Children.Add(Geometry.Parse("M346 301 H166 C157.709 301 151 294.291 151 286 C151 277.709 157.709 271 166 271 H346 C354.291 271 361 277.709 361 286 C361 294.291 354.291 301 346 301 Z"));
        whiteLines.Children.Add(Geometry.Parse("M346 361 H166 C157.709 361 151 354.291 151 346 C151 337.709 157.709 331 166 331 H346 C354.291 331 361 337.709 361 346 C361 354.291 354.291 361 346 361 Z"));
        whiteLines.Children.Add(Geometry.Parse("M286 421 H166 C157.709 421 151 414.291 151 406 C151 397.709 157.709 391 166 391 H286 C294.291 391 301 397.709 301 406 C301 414.291 294.291 421 286 421 Z"));
        group.Children.Add(new GeometryDrawing(new SolidColorBrush(Color.FromRgb(0xFF, 0xF5, 0xF5)), null, whiteLines));

        var rightLines = new GeometryGroup();
        rightLines.Children.Add(Geometry.Parse("M256 421 H286 C294.291 421 301 414.291 301 406 C301 397.709 294.291 391 286 391 H256 Z"));
        rightLines.Children.Add(Geometry.Parse("M256 361 H346 C354.291 361 361 354.291 361 346 C361 337.709 354.291 331 346 331 H256 Z"));
        rightLines.Children.Add(Geometry.Parse("M256 301 H346 C354.291 301 361 294.291 361 286 C361 277.709 354.291 271 346 271 H256 Z"));
        rightLines.Children.Add(Geometry.Parse("M256 241 H346 C354.291 241 361 234.291 361 226 C361 217.709 354.291 211 346 211 H256 Z"));
        group.Children.Add(new GeometryDrawing(new SolidColorBrush(Color.FromRgb(0xE3, 0xE7, 0xEA)), null, rightLines));

        var image = new DrawingImage(group);
        image.Freeze();
        return image;
    }

    // Converted faithfully from svg/file.svg
    private static ImageSource CreateWindowsFolderIcon()
    {
        var group = new DrawingGroup();

        var backBrush = new LinearGradientBrush(
            Color.FromRgb(0x00, 0x5E, 0xCE),
            Color.FromRgb(0x24, 0x88, 0xFF),
            new Point(0, 1),
            new Point(1, 0));

        var frontBrush = new LinearGradientBrush(
            Color.FromRgb(0x00, 0x96, 0x9B),
            Color.FromRgb(0x00, 0xD7, 0xDF),
            new Point(0, 1),
            new Point(1, 0));

        var lineBrush = new LinearGradientBrush(
            Color.FromRgb(0xB3, 0xD8, 0xF4),
            Color.FromRgb(0xD1, 0xE7, 0xF8),
            new Point(0, 1),
            new Point(1, 0));

        group.Children.Add(new GeometryDrawing(
            backBrush,
            null,
            Geometry.Parse("M59 11 H26 C25.17 11 23.88 10.466 23.293 9.879 L19.121 5.707 C18.148 4.734 16.376 4 15 4 H5 C2.243 4 0 6.243 0 9 V55 C0 57.757 2.243 60 5 60 H59 C61.757 60 64 57.757 64 55 V16 C64 13.243 61.757 11 59 11 Z")));

        group.Children.Add(new GeometryDrawing(
            frontBrush,
            null,
            Geometry.Parse("M59 18 H5 C2.243 18 0 20.243 0 23 V55 C0 57.757 2.243 60 5 60 H59 C61.757 60 64 57.757 64 55 V23 C64 20.243 61.757 18 59 18 Z")));

        group.Children.Add(new GeometryDrawing(
            lineBrush,
            null,
            Geometry.Parse("M39 36 H25 A2 2 0 0 1 25 32 H39 A2 2 0 0 1 39 36 Z")));

        group.Children.Add(new GeometryDrawing(
            lineBrush,
            null,
            Geometry.Parse("M39 46 H25 A2 2 0 0 1 25 42 H39 A2 2 0 0 1 39 46 Z")));

        var image = new DrawingImage(group);
        image.Freeze();
        return image;
    }

    // Converted from svg/grupa.svg (soft light tint for dark frosted glass background)
    private static ImageSource CreateEmptyGroupIcon()
    {
        var geometry = Geometry.Parse(
            "F0 M509.703 224 L465.859 384 C456.171 419.344 419.703 448 384.398 448 H216 C207.164 448 200 440.836 200 432 C200 423.164 207.164 416 216 416 H385.172 C407.242 416 430.031 398.094 436.094 376 L475.547 232 C481.594 209.906 468.609 192 446.547 192 H190.824 C168.758 192 145.965 209.906 139.91 232 L116.008 319.242 C115.985 319.328 115.938 319.414 115.91 319.5 L99.726 378.57 C93.875 400.141 74.168 416 50.75 416 C22.723 416 0 393.281 0 365.25 V160 C0 125.906 26.684 98.117 60.297 96.188 L83.625 55.157 C91.312 41.633 111.113 32 128.789 32 H224.789 C242.461 32 262.344 41.633 270.156 55.156 L293.734 96 H432 C440.836 96 448 103.164 448 112 C448 120.836 440.836 128 432 128 H288 C278.516 128 267.734 121.609 262.867 112.688 L244.719 79.438 C239.797 70.422 227.266 64 216.125 64 H135.453 C124.312 64 111.832 70.422 106.984 79.438 L89.117 112.688 C84.324 121.609 77.48 128 64 128 C48.91 128 32 145.906 32 168 V360.5 C32 371.547 40.953 380.5 52 380.5 C61.25 380.5 69.035 374.219 71.32 365.688 L110.141 224 C119.825 188.656 156.297 160 191.602 160 H463.305 C492.728 160 511.98 179.904 512 206.994 A64 64 0 0 1 509.703 224 Z M152 416 C160.836 416 168 423.164 168 432 C168 440.836 160.836 448 152 448 C143.164 448 136 440.836 136 432 C136 423.164 143.164 416 152 416 Z");

        var drawing = new GeometryDrawing(
            new SolidColorBrush(Color.FromRgb(0xE6, 0xE7, 0xEC)),
            null,
            geometry);

        var image = new DrawingImage(drawing);
        image.Freeze();
        return image;
    }

    // Converted from svg/video.svg (crisp translucent frame + play button overlay on dark glass)
    private static DrawingGroup CreateVideoFrameOverlay()
    {
        var group = new DrawingGroup();

        var frameBrush = new SolidColorBrush(Color.FromArgb(0xE8, 0x16, 0x17, 0x1C));
        var playBrush = new SolidColorBrush(Color.FromArgb(0xEE, 0xF5, 0xF5, 0xF7));
        var holeBrush = new SolidColorBrush(Color.FromArgb(0xCC, 0xD8, 0xDA, 0xE0));

        // Outer film border (leaves center (11,8,38,44) transparent for video thumbnail preview)
        group.Children.Add(new GeometryDrawing(
            frameBrush,
            null,
            Geometry.Parse("F0 M56 6 H4 C1.794 6 0 7.794 0 10 V50 C0 52.206 1.794 54 4 54 H56 C58.206 54 60 52.206 60 50 V10 C60 7.794 58.206 6 56 6 Z M11 8 H49 V52 H11 Z")));

        // Subtle film sprocket highlights on left and right strips
        var holes = new GeometryGroup();
        holes.Children.Add(Geometry.Parse("M4 8 H9 V13 H2 V10 C2 8.897 2.897 8 4 8 Z M2 15 H9 V21 H2 Z M2 23 H9 V29 H2 Z M2 31 H9 V37 H2 Z M2 39 H9 V45 H2 Z M2 47 H9 V52 H4 C2.897 52 2 51.103 2 50 Z"));
        holes.Children.Add(Geometry.Parse("M51 8 H56 C57.103 8 58 8.897 58 10 V13 H51 Z M51 15 H58 V21 H51 Z M51 23 H58 V29 H51 Z M51 31 H58 V37 H51 Z M51 39 H58 V45 H51 Z M51 47 H58 V50 C58 51.103 57.103 52 56 52 H51 Z"));
        group.Children.Add(new GeometryDrawing(holeBrush, null, holes));

        // Centered play button icon from svg/video.svg
        group.Children.Add(new GeometryDrawing(
            playBrush,
            new Pen(new SolidColorBrush(Color.FromArgb(0x88, 0x00, 0x00, 0x00)), 0.8),
            Geometry.Parse("M37.674 27.441 L27.993 20.586 C26.943 19.844 25.568 19.757 24.432 20.358 C23.549 20.824 23 21.74 23 22.74 V36.854 C23 38.03 23.651 39.098 24.701 39.641 C25.751 40.184 27.018 40.098 27.993 39.413 L37.674 32.558 C38.504 31.97 39 31.013 39 29.999 C39 28.985 38.504 28.028 37.674 27.441 Z")));

        group.Freeze();
        return group;
    }

    [Flags]
    private enum Siigbf
    {
        ResizeToFit = 0x00,
        ThumbnailOnly = 0x08
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeSize
    {
        public int Width;
        public int Height;
    }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("BCC18B79-BA16-442F-80C4-8A59C30C463B")]
    private interface IShellItemImageFactory
    {
        [PreserveSig]
        int GetImage(NativeSize size, Siigbf flags, out IntPtr phbm);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHCreateItemFromParsingName(
        string pszPath,
        IntPtr pbc,
        ref Guid riid,
        [MarshalAs(UnmanagedType.IUnknown)] out object ppv);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(IntPtr hObject);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShFileInfo
    {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
        public string szTypeName;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfo(
        string pszPath,
        uint dwFileAttributes,
        ref ShFileInfo psfi,
        uint cbSizeFileInfo,
        uint uFlags);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr hIcon);
}
