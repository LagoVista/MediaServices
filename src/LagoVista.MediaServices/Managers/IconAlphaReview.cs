using System.Collections.Generic;

namespace LagoVista.MediaServices.Managers
{
    public static class IconAlphaReview
    {
        // Consume the transparency mask from its outside edges. Only enclosed holes remain.
        public static int CountEnclosed(bool[,] clear)
        {
            int height = clear.GetLength(0), width = clear.GetLength(1);
            var pending = new Queue<(int x, int y)>();
            void Visit(int x, int y)
            {
                if (x < 0 || y < 0 || x >= width || y >= height || !clear[y,x]) return;
                clear[y,x] = false;
                pending.Enqueue((x,y));
            }
            for (int x = 0; x < width; x++) { Visit(x,0); Visit(x,height-1); }
            for (int y = 0; y < height; y++) { Visit(0,y); Visit(width-1,y); }
            while (pending.Count > 0)
            {
                var (x,y) = pending.Dequeue();
                Visit(x-1,y); Visit(x+1,y); Visit(x,y-1); Visit(x,y+1);
            }
            int holes = 0;
            foreach (bool pixel in clear) if (pixel) holes++;
            return holes;
        }
    }
}
