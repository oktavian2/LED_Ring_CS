using ConsoleRGBColors;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Numerics;
using System.Reflection.Metadata;
using System.Text;

namespace ColorConsoleTest
{
    public class CAirclock
    {
        private CRGBValue[] _ledColor = new CRGBValue[120];
        private CConsoleCoordinate[] _consoleLEDPositions = new CConsoleCoordinate[120];

        public CRGBValue[] LEDColor { get => _ledColor; set => _ledColor = value; }
        private int _consoleRadius = 0;



        public CAirclock(int consoleRadius=50)
        {
            _consoleRadius = consoleRadius;
            InitLedColor();
            CalculateConsoleClock(consoleRadius);
        }


        public void ClearAll(int r=0, int g=0, int b=0)
        {
            for (int i = 0; i < 120; i++)
            {
                _ledColor[i].R = r;
                _ledColor[i].G = r;
                _ledColor[i].B = r;
            }
        }
        public void ClearOuter(int r = 0, int g = 0, int b = 0)
        {
            for (int i = 0; i < 60; i++)
            {
                _ledColor[i].R = r;
                _ledColor[i].G = r;
                _ledColor[i].B = r;
            }
        }
        public void ClearInner(int r = 0, int g = 0, int b = 0)
        {
            for (int i = 0; i < 60; i++)
            {
                _ledColor[i+60].R = r;
                _ledColor[i+60].G = r;
                _ledColor[i+60].B = r;
            }
        }

        private void InitLedColor()
        {
            for(int i=0;i<120;i++)
            {
                _ledColor[i] = new CRGBValue(0, 0, 0);

            }
        }

        private void CalculateConsoleClock(int consoleRadius )
        {
            Console.SetWindowSize(consoleRadius * 2+1, consoleRadius * 2+1);
            for (int i = 0; i < 60; i++)
            {
                Vector2 outerV = Vector2.Transform(Vector2.Transform(new Vector2(1, 0), Matrix3x2.CreateRotation(float.DegreesToRadians(90 - (i * 6)))), Matrix3x2.CreateScale(consoleRadius));
                Vector2 innerV = Vector2.Transform(Vector2.Transform(new Vector2(1, 0), Matrix3x2.CreateRotation(float.DegreesToRadians(90 - (i * 6)))), Matrix3x2.CreateScale(consoleRadius*0.8f));

                //Vector2 vin = Vector2.Transform(Vector2.Transform(Vector2.Transform( new Vector2(1, 0), Matrix3x2.CreateRotation(float.DegreesToRadians(90-(i * 6)))), Matrix3x2.CreateScale(consoleRadius)), Matrix3x2.CreateTranslation(consoleRadius, -consoleRadius));
                _consoleLEDPositions[i] = new CConsoleCoordinate((int)outerV.X+ consoleRadius, (int) ((consoleRadius- outerV.Y)*0.5));
                _consoleLEDPositions[i].Index = i;
                _consoleLEDPositions[i+60] = new CConsoleCoordinate((int)innerV.X + consoleRadius, (int)((consoleRadius - innerV.Y) * 0.5));
                _consoleLEDPositions[i+60].Index = i+60;


            }

        }


        /// <summary>
        /// Sets the LEDs of the outer circle 
        /// </summary>
        /// <param name="pos">The position starts at 12 o'clock and gos clockwise ;-)</param>
        /// <param name="r"></param>
        /// <param name="g"></param>
        /// <param name="b"></param>
        public void SetOuter(int pos, int r, int g, int b)
        {
            if (pos >= 0 && pos < 60)
            {
                _ledColor[pos].R = r;
                _ledColor[pos].G = g;
                _ledColor[pos].B = b;
            }
            else
            {
                throw new IndexOutOfRangeException("Indoex must be between >=0 and <60");
            }

        }

        /// <summary>
        /// Sets the LEDs of the inner circle 
        /// </summary>
        /// <param name="pos">The position starts at 12 o'clock and gos clockwise ;-)</param>
        /// <param name="r"></param>
        /// <param name="g"></param>
        /// <param name="b"></param>
        public void SetInner(int pos, int r, int g, int b)
        {
            if (pos >= 0 && pos < 60)
            {
                _ledColor[pos + 60].R = r;
                _ledColor[pos + 60].G = g;
                _ledColor[pos + 60].B = b;
            }
            else
            {
                throw new IndexOutOfRangeException("Indoex must be between >=0 and <60");
            }
          
        }
         /// <summary>
         /// Updates all LED data to the AirClock PCB and repaints the Console Clock
         /// </summary>
        public void Update()
        {
            PrintToConsole();
            UpdateAirClock();
        }

        private void UpdateAirClock()
        {

        }


        private void PrintToConsole()
        {
            // Console.SetCursorPosition(0, 0);
            Console.Clear();
            //Console.BackgroundColor = ConsoleColor.DarkGray;
            for (int line = 0; line < _consoleRadius ; line++)
            {
                int lastRowIndex = 0;
                foreach (CConsoleCoordinate cpos in _consoleLEDPositions.Where(pos => pos.Line == line).OrderBy(pos => pos.Row))
                {


                    Console.Write(GetSpaces(cpos.Row - lastRowIndex));
                  //  Console.WriteLine($"{"■".ChangeStringBackColor(40,40,40)}");
                    Console.Write($"{"■".ChangeStringForeColor(_ledColor[cpos.Index].R, _ledColor[cpos.Index].G, _ledColor[cpos.Index].B).ChangeStringBackColor(40,40,40)}");

                    lastRowIndex = cpos.Row + 1;
                }
                Console.WriteLine(""); //New Line

            }
                Console.CursorTop=0;
        }

        private string GetSpaces(int count)
        {
            string spaces = "";
            for(int i = 0; i < count;i++)
            {
                spaces += " ";
            }
            return spaces;
        }


    }
}
