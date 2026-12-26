using System.Drawing;
using System.Drawing.Drawing2D;

namespace BatterieWidget
{
    /// <summary>Dessin de la manette, partagé entre le widget et l'icône des .exe.</summary>
    public static class Glyph
    {
        /// <summary>Dessine une manette de largeur donnée ; hauteur = largeur * 0,7.</summary>
        public static void Gamepad(Graphics g, float x, float y, float width, Color color)
        {
            GraphicsState saved = g.Save();
            float s = width / 20f;
            g.TranslateTransform(x, y);
            g.ScaleTransform(s, s);
            g.TranslateTransform(-2f, -5.5f);

            using (var pen = new Pen(color, 1.7f))
            using (var brush = new SolidBrush(color))
            using (var body = new GraphicsPath())
            {
                pen.LineJoin = LineJoin.Round;
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;

                body.AddLine(8f, 6.5f, 16f, 6.5f);
                body.AddBezier(16f, 6.5f, 18.5f, 6.5f, 20f, 8f, 20.5f, 10f);
                body.AddBezier(20.5f, 10f, 21.2f, 13f, 22f, 15f, 21.4f, 17f);
                body.AddBezier(21.4f, 17f, 20.7f, 19.3f, 18.3f, 19.2f, 17f, 17.4f);
                body.AddLine(17f, 17.4f, 15.2f, 15f);
                body.AddLine(15.2f, 15f, 8.8f, 15f);
                body.AddLine(8.8f, 15f, 7f, 17.4f);
                body.AddBezier(7f, 17.4f, 5.7f, 19.2f, 3.3f, 19.3f, 2.6f, 17f);
                body.AddBezier(2.6f, 17f, 2f, 15f, 2.8f, 13f, 3.5f, 10f);
                body.AddBezier(3.5f, 10f, 4f, 8f, 5.5f, 6.5f, 8f, 6.5f);
                body.CloseFigure();
                g.DrawPath(pen, body);

                g.DrawLine(pen, 6.6f, 10.8f, 9.4f, 10.8f);
                g.DrawLine(pen, 8f, 9.4f, 8f, 12.2f);
                g.FillEllipse(brush, 14f, 10.8f, 2f, 2f);
                g.FillEllipse(brush, 16.2f, 8.7f, 2f, 2f);
            }
            g.Restore(saved);
        }
    }
}
