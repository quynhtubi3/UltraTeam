param(
    [string]$Source=(Join-Path (Split-Path -Parent $PSScriptRoot) 'assets/branding/3TViewer.ico'),
    [string]$Output=(Join-Path (Split-Path -Parent $PSScriptRoot) 'assets/3TView.ico')
)
$ErrorActionPreference='Stop'
$fromIcon=[IO.Path]::GetExtension($Source) -eq '.ico'
$trimBadge=$fromIcon -and ([IO.Path]::GetFullPath($Source) -eq [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../assets/branding/3TViewer.ico')))
if($fromIcon){
    Add-Type -AssemblyName PresentationCore
    $sourcePath=(Resolve-Path -LiteralPath $Source).Path
    $decoder=[Windows.Media.Imaging.IconBitmapDecoder]::new([uri]$sourcePath,0,1)
    $frame=$decoder.Frames | Sort-Object PixelWidth -Descending | Select-Object -First 1
    $encoder=[Windows.Media.Imaging.PngBitmapEncoder]::new()
    $encoder.Frames.Add($frame)
    [IO.Directory]::CreateDirectory((Split-Path -Parent $Output)) | Out-Null
    $preview=[IO.Path]::ChangeExtension($Output,'.png')
    $stream=[IO.File]::Create($preview)
    try{$encoder.Save($stream)}finally{$stream.Dispose()}
    if($decoder.Frames.Count -gt 1 -or $frame.PixelWidth -ne 256 -or $frame.PixelHeight -ne 256){
        Copy-Item -LiteralPath $sourcePath -Destination $Output
        "Wrote $Output and $preview"
        return
    }
    # Supply smaller shell and tray sizes from the original artwork.
    $Source=$preview
}
Add-Type -AssemblyName System.Drawing
Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;

public static class NovaIconBuilder {
    private static readonly int[] Sizes = { 16, 24, 32, 48, 64, 128, 256 };

    public static void Build(string sourcePath, string icoPath, string previewPath, bool fromIcon) {
        if (fromIcon) previewPath = null;
        using (var source = new Bitmap(sourcePath))
        using (var master = previewPath == null ? (Bitmap)source.Clone() :
               source.GetPixel(0, 0).A == 0 ? new Bitmap(source) : MaskRoundedSquare(source)) {
            if (previewPath != null)
                using (var preview = Resize(master, 256)) preview.Save(previewPath, ImageFormat.Png);
            var images = new List<byte[]>();
            foreach (var size in Sizes) {
                if (size == master.Width && size == master.Height) images.Add(ToIconBitmap(master));
                else using (var scaled = Resize(master, size)) images.Add(ToIconBitmap(scaled));
            }
            WriteIco(icoPath, images);
        }
    }

    // The source artwork is a rounded, nearly black square. Rebuild its alpha from the fitted
    // superellipse and unblend the black matte so the icon has clean transparent corners.
    private static Bitmap MaskRoundedSquare(Bitmap source) {
        int width = source.Width, height = source.Height;
        double radius = width * 122.0 / 1024.0;
        const double exponent = 1.7;
        var result = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        var sourceRect = new Rectangle(0, 0, width, height);
        var targetRect = sourceRect;
        BitmapData read = source.LockBits(sourceRect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        BitmapData write = result.LockBits(targetRect, ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        try {
            var row = new byte[width * 4];
            var output = new byte[write.Stride * height];
            for (int y = 0; y < height; y++) {
                Marshal.Copy(IntPtr.Add(read.Scan0, y * read.Stride), row, 0, width * 4);
                int rowStart = y * write.Stride;
                for (int x = 0; x < width; x++) {
                    double coverage = 0;
                    for (int sy = 0; sy < 4; sy++) {
                        for (int sx = 0; sx < 4; sx++) {
                            double px = x + (sx + 0.5) / 4.0;
                            double py = y + (sy + 0.5) / 4.0;
                            double dx = Math.Max(0, Math.Max(radius - px, px - (width - radius)));
                            double dy = Math.Max(0, Math.Max(radius - py, py - (height - radius)));
                            if (Math.Pow(dx / radius, exponent) + Math.Pow(dy / radius, exponent) <= 1.0) coverage += 1;
                        }
                    }
                    coverage /= 16.0;
                    int sourceIndex = x * 4, targetIndex = rowStart + x * 4;
                    if (coverage <= 0) continue;
                    output[targetIndex] = (byte)Math.Min(255, row[sourceIndex] / coverage);
                    output[targetIndex + 1] = (byte)Math.Min(255, row[sourceIndex + 1] / coverage);
                    output[targetIndex + 2] = (byte)Math.Min(255, row[sourceIndex + 2] / coverage);
                    output[targetIndex + 3] = (byte)Math.Round(coverage * 255);
                }
            }
            Marshal.Copy(output, 0, write.Scan0, output.Length);
        } finally {
            source.UnlockBits(read);
            result.UnlockBits(write);
        }
        return result;
    }

    private static Bitmap Resize(Bitmap source, int size) {
        var result = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using (var graphics = Graphics.FromImage(result)) {
            graphics.CompositingMode = CompositingMode.SourceCopy;
            graphics.CompositingQuality = CompositingQuality.HighQuality;
            graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
            graphics.SmoothingMode = SmoothingMode.HighQuality;
            graphics.DrawImage(source, new Rectangle(0, 0, size, size), 0, 0, source.Width, source.Height, GraphicsUnit.Pixel);
        }
        return result;
    }

    // Classic 32-bit DIB entries keep the ICO readable by Inno Setup and older shell code.
    private static byte[] ToIconBitmap(Bitmap image) {
        int size = image.Width;
        int maskStride = ((size + 31) / 32) * 4;
        int xorLength = size * size * 4;
        int andLength = maskStride * size;
        var buffer = new byte[40 + xorLength + andLength];
        using (var writer = new BinaryWriter(new MemoryStream(buffer))) {
            writer.Write(40); writer.Write(size); writer.Write(size * 2);
            writer.Write((short)1); writer.Write((short)32); writer.Write(0);
            writer.Write(xorLength + andLength); writer.Write(0); writer.Write(0);
            writer.Write(0); writer.Write(0);
            for (int y = size - 1; y >= 0; y--) {
                for (int x = 0; x < size; x++) {
                    Color color = image.GetPixel(x, y);
                    writer.Write(color.B); writer.Write(color.G); writer.Write(color.R); writer.Write(color.A);
                }
            }
            var empty = new byte[maskStride];
            for (int y = 0; y < size; y++) {
                Array.Clear(empty, 0, empty.Length);
                for (int x = 0; x < size; x++) {
                    if (image.GetPixel(x, size - 1 - y).A == 0) empty[x / 8] |= (byte)(0x80 >> (x % 8));
                }
                writer.Write(empty);
            }
        }
        return buffer;
    }

    private static void WriteIco(string path, IList<byte[]> images) {
        using (var stream = File.Create(path))
        using (var writer = new BinaryWriter(stream)) {
            writer.Write((short)0); writer.Write((short)1); writer.Write((short)images.Count);
            int offset = 6 + 16 * images.Count;
            for (int index = 0; index < images.Count; index++) {
                int size = Sizes[index];
                writer.Write((byte)(size >= 256 ? 0 : size));
                writer.Write((byte)(size >= 256 ? 0 : size));
                writer.Write((byte)0); writer.Write((byte)0);
                writer.Write((short)1); writer.Write((short)32);
                writer.Write(images[index].Length); writer.Write(offset);
                offset += images[index].Length;
            }
            foreach (var image in images) writer.Write(image);
        }
    }
}
'@ -ReferencedAssemblies System.Drawing
[IO.Directory]::CreateDirectory((Split-Path -Parent $Output)) | Out-Null
$preview=[IO.Path]::ChangeExtension($Output,'.png')
if($trimBadge){
    # The supplied blue disk is centered at (127,126). Keep the original
    # interior and clip inside the uneven white halo, including antialiasing.
    $bitmap=[Drawing.Bitmap]::new([IO.Path]::GetFullPath($Source))
    try {
        $badge=$bitmap.Clone([Drawing.Rectangle]::new(9,8,236,236),[Drawing.Imaging.PixelFormat]::Format32bppArgb)
    } finally { $bitmap.Dispose() }
    try {
        for($y=0;$y -lt 236;$y++){
            for($x=0;$x -lt 236;$x++){
                $distance=[Math]::Sqrt(($x-117.5)*($x-117.5)+($y-117.5)*($y-117.5))
                if($distance -le 117.5){continue}
                $alpha=[int](255*[Math]::Max(0.0,118.5-$distance))
                if(!$alpha){$badge.SetPixel($x,$y,[Drawing.Color]::FromArgb(0));continue}
                $badge.SetPixel($x,$y,[Drawing.Color]::FromArgb($alpha,$badge.GetPixel($x,$y)))
            }
        }
        $badge.Save($preview,[Drawing.Imaging.ImageFormat]::Png)
    } finally { $badge.Dispose() }
}
[NovaIconBuilder]::Build((Resolve-Path $Source).Path,[IO.Path]::GetFullPath($Output),[IO.Path]::GetFullPath($preview),$fromIcon)
"Wrote $Output and $preview"
