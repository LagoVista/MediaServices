using System;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace LagoVista.MediaServices.Managers
{
    public static class IconLayout
    {
        public static Image<Rgba32> Render(byte[] data, bool transparent)
        {
            var image = Image.Load<Rgba32>(data);
            if (!transparent) return image;
            using (image)
            {
                int w = image.Width, h = image.Height;
                int left = w, top = h, right = -1, bottom = -1;
                var clear = new bool[h,w];
                for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    if (image[x,y].A < 128) { clear[y,x] = true; continue; }
                    left = Math.Min(left,x); top = Math.Min(top,y);
                    right = Math.Max(right,x); bottom = Math.Max(bottom,y);
                }
                if (right < left) throw new InvalidOperationException("No visible icon artwork at 50% alpha.");
                if (left == 0 && top == 0 && right == w-1 && bottom == h-1 &&
                    image[0,0].A >= 128 && image[w-1,0].A >= 128 &&
                    image[0,h-1].A >= 128 && image[w-1,h-1].A >= 128)
                    throw new InvalidOperationException("Transparent icon required. The supplied artwork has an opaque background.");

                // Only interior gaps remain marked after flooding the exterior.
                IconAlphaReview.CountEnclosed(clear);
                for (int y = top; y <= bottom; y++)
                for (int x = left; x <= right; x++)
                    if (clear[y,x]) image[x,y] = new Rgba32(255,255,255,255);

                int size = Math.Max(w,h);
                double scale = size * 0.85 / Math.Max(right-left+1, bottom-top+1);
                int width = Math.Max(1,(int)Math.Round((right-left+1)*scale));
                int height = Math.Max(1,(int)Math.Round((bottom-top+1)*scale));
                image.Mutate(c => c.Crop(new Rectangle(left,top,right-left+1,bottom-top+1))
                    .Resize(width,height));
                var output = new Image<Rgba32>(size,size);
                for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                    output[x+(size-width)/2,y+(size-height)/2] = Solid(image[x,y]);
                return output;
            }
        }

        // Keep antialiased contours, correct near-opaque provider and resampling values.
        private static Rgba32 Solid(Rgba32 p)
        {
            if (p.A <= 5) return default;
            if (p.A >= 250)
            {
                p.A = 255;
                if (p.R >= 248 && p.G >= 248 && p.B >= 248)
                    return new Rgba32(255,255,255,255);
            }
            return p;
        }

        public static void Resize(Image<Rgba32> image, int size)
        {
            image.Mutate(c => c.Resize(size,size));
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
                image[x,y] = Solid(image[x,y]);
        }
    }
}
