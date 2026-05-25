using System;
using System.Collections.Generic;
using System.Text;

namespace ColorConsoleTest
{
    public class CRGBValue
    {
        private int _r;
        private int _g;
        private int _b;

        public CRGBValue(int r, int g, int b)
        {
            R = r;
            G = g;
            B = b;
        }

        public int R { get => _r; set => _r = value; }
        public int G { get => _g; set => _g = value; }
        public int B { get => _b; set => _b = value; }
    }
}
