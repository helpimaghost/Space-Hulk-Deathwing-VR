using System.Drawing;
using System.Drawing.Imaging;
using SHDVRInstaller;

// IconGen icon <app.ico>
// IconGen banner <out.png> <width> [art|splash <image>]
static class IconGen
{
    static void Main(string[] args)
    {
        if (args[0] == "icon") { Art.SaveIcon(args[1]); return; }

        using (var banner = new Banner { Width = int.Parse(args[2]), Height = 118, Subtitle = "VR launcher   ·   UEVR profile   ·   Last Light of Dawn   ·   Enhanced 4k Texture Pack" })
        using (var bmp = new Bitmap(banner.Width, banner.Height))
        {
            if (args.Length > 4)
            {
                var img = Image.FromFile(args[4]);
                if (args[3] == "splash") banner.Splash = img; else banner.Background = img;
            }
            banner.DrawToBitmap(bmp, new Rectangle(0, 0, bmp.Width, bmp.Height));
            bmp.Save(args[1], ImageFormat.Png);
        }
    }
}
