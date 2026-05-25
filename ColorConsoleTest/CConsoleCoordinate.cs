using System;
using System.Collections.Generic;
using System.Text;

namespace ColorConsoleTest
{
    public class CConsoleCoordinate
    {
        private int _row;
        private int _line;
        private int _index;


        public CConsoleCoordinate(int row, int line)
        {
            Row = row;
            Line = line;
        }

        public int Row { get => _row; set => _row = value; }
        public int Line { get => _line; set => _line = value; }
        public int Index { get => _index; set => _index = value; }
    }
}
