using System.Drawing.Drawing2D;
using GuessNumber.Core.Models;

namespace GuessNumber.App.Controls;

/// <summary>
/// Contrôle graphique personnalisé affichant le rétrécissement des bornes [MIN, MAX] et les derniers coups.
/// </summary>
public sealed class RangeBarControl : Control
{
    private int _initMin = 1;
    private int _initMax = 100;
    private int _curMin = 1;
    private int _curMax = 100;
    private List<PublicMoveInfo> _moves = [];
    private int? _secret;

    public RangeBarControl()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
        BackColor = Color.FromArgb(20, 26, 38);
        Height = 118;
    }

    public void UpdateRange(
        int initMin,
        int initMax,
        int curMin,
        int curMax,
        List<PublicMoveInfo> moves,
        int? secret = null)
    {
        _initMin = initMin;
        _initMax = initMax;
        _curMin = curMin;
        _curMax = curMax;
        _moves = moves;
        _secret = secret;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        var padX = 40f;
        var trackW = Math.Max(40f, Width - 2 * padX);
        var barY = 44f;
        var barH = 22f;
        var span = Math.Max(1.0, _initMax - _initMin);

        float ToX(int val)
        {
            var ratio = Math.Clamp((val - _initMin) / span, 0.0, 1.0);
            return padX + (float)(ratio * trackW);
        }

        // Bordure du contrôle
        using (var borderPen = new Pen(Color.FromArgb(45, 55, 72), 1))
            g.DrawRectangle(borderPen, 0, 0, Width - 1, Height - 1);

        // Piste complète (zone éliminée)
        using (var trackBrush = new SolidBrush(Color.FromArgb(43, 50, 66)))
        using (var trackPen = new Pen(Color.FromArgb(65, 76, 98), 1))
        {
            g.FillRectangle(trackBrush, padX, barY, trackW, barH);
            g.DrawRectangle(trackPen, padX, barY, trackW, barH);
        }

        // Zone active [curMin, curMax]
        var xMin = ToX(_curMin);
        var xMax = ToX(_curMax);
        if (xMax - xMin < 5f)
        {
            var mid = (xMin + xMax) / 2f;
            xMin = mid - 2.5f;
            xMax = mid + 2.5f;
        }

        using (var activeBrush = new SolidBrush(Color.FromArgb(16, 185, 129)))
        using (var activePen = new Pen(Color.FromArgb(52, 211, 153), 2))
        {
            g.FillRectangle(activeBrush, xMin, barY, xMax - xMin, barH);
            g.DrawRectangle(activePen, xMin, barY, xMax - xMin, barH);
        }

        using var labelFont = new Font("Segoe UI", 8.5f, FontStyle.Regular);
        using var boldFont = new Font("Segoe UI", 9f, FontStyle.Bold);
        using var grayBrush = new SolidBrush(Color.FromArgb(148, 163, 184));
        using var minBrush = new SolidBrush(Color.FromArgb(56, 189, 248));
        using var maxBrush = new SolidBrush(Color.FromArgb(245, 158, 11));
        using var minPen = new Pen(Color.FromArgb(56, 189, 248), 2);
        using var maxPen = new Pen(Color.FromArgb(245, 158, 11), 2);

        // Bornes initiales
        DrawCenteredText(g, _initMin.ToString(), labelFont, grayBrush, padX, barY + barH + 14);
        DrawCenteredText(g, _initMax.ToString(), labelFont, grayBrush, padX + trackW, barY + barH + 14);

        // Marqueurs MIN / MAX actuels
        g.DrawLine(minPen, xMin, barY - 8, xMin, barY + barH + 6);
        DrawCenteredText(g, $"MIN: {_curMin}", boldFont, minBrush, xMin, barY - 19);

        g.DrawLine(maxPen, xMax, barY - 8, xMax, barY + barH + 6);
        DrawCenteredText(g, $"MAX: {_curMax}", boldFont, maxBrush, xMax, barY + barH + 28);

        // Derniers essais (jusqu'à 8)
        foreach (var move in _moves.TakeLast(8))
        {
            if (!move.Guess.HasValue) continue;
            var gx = ToX(move.Guess.Value);
            var color = move.Outcome switch
            {
                "trouve" => Color.FromArgb(34, 197, 94),
                "trop_petit" => Color.FromArgb(56, 189, 248),
                _ => Color.FromArgb(251, 146, 60)
            };
            using var pinBrush = new SolidBrush(color);
            using var pinPen = new Pen(Color.FromArgb(15, 23, 42), 1.5f);
            g.FillEllipse(pinBrush, gx - 4.5f, barY + (barH / 2f) - 4.5f, 9f, 9f);
            g.DrawEllipse(pinPen, gx - 4.5f, barY + (barH / 2f) - 4.5f, 9f, 9f);
        }

        // Secret révélé en fin de manche
        if (_secret.HasValue)
        {
            var sx = ToX(_secret.Value);
            var tri = new[]
            {
                new PointF(sx, barY - 2),
                new PointF(sx - 6, barY - 12),
                new PointF(sx + 6, barY - 12)
            };
            using var goldBrush = new SolidBrush(Color.FromArgb(250, 204, 21));
            g.FillPolygon(goldBrush, tri);
            DrawCenteredText(g, $"Secret: {_secret.Value}", boldFont, goldBrush, sx, 11);
        }
    }

    private static void DrawCenteredText(Graphics g, string text, Font font, Brush brush, float cx, float cy)
    {
        var size = g.MeasureString(text, font);
        var x = Math.Clamp(cx - size.Width / 2f, 4f, Math.Max(4f, g.VisibleClipBounds.Width - size.Width - 4f));
        g.DrawString(text, font, brush, x, cy - size.Height / 2f);
    }
}
