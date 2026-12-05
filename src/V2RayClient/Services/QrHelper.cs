using System.Drawing.Imaging;
using QRCoder;
using ZXing;
using ZXing.Windows.Compatibility;

namespace V2RayClient.Services;

public static class QrHelper
{
    public static string GenerateQrPngDataUri(string text)
    {
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(text, QRCodeGenerator.ECCLevel.M);
        using var pngQr = new PngByteQRCode(data);
        var pngBytes = pngQr.GetGraphic(10, [16, 24, 38], [255, 255, 255]);
        return "data:image/png;base64," + Convert.ToBase64String(pngBytes);
    }

    public static List<string> ScanAllScreensForQr()
    {
        var results = new List<string>();
        foreach (var screen in Screen.AllScreens)
        {
            try
            {
                var bounds = screen.Bounds;
                using var bmp = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppArgb);
                using (var g = Graphics.FromImage(bmp))
                {
                    g.CopyFromScreen(bounds.Location, Point.Empty, bounds.Size);
                }
                results.AddRange(DecodeQrFromBitmap(bmp));
            }
            catch
            {
                // Ignore inaccessible displays
            }
        }
        return results.Distinct(StringComparer.Ordinal).ToList();
    }

    public static List<string> DecodeQrFromFile(string filePath)
    {
        using var bmp = new Bitmap(filePath);
        return DecodeQrFromBitmap(bmp);
    }

    public static List<string> DecodeQrFromBitmap(Bitmap bitmap)
    {
        var found = new List<string>();
        var reader = new BarcodeReader
        {
            AutoRotate = true,
            Options = new ZXing.Common.DecodingOptions
            {
                TryHarder = true,
                PossibleFormats = [BarcodeFormat.QR_CODE]
            }
        };

        var multi = reader.DecodeMultiple(bitmap);
        if (multi != null)
        {
            foreach (var r in multi)
            {
                if (!string.IsNullOrWhiteSpace(r?.Text))
                    found.Add(r.Text.Trim());
            }
        }
        else
        {
            var single = reader.Decode(bitmap);
            if (!string.IsNullOrWhiteSpace(single?.Text))
                found.Add(single.Text.Trim());
        }

        return found;
    }
}
