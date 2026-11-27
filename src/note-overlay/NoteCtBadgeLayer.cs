using System.Drawing.Drawing2D;
using TskBattle.LiveState;

namespace TskBattle.TurnOverlay;

public sealed record OverlayRenderContext(
    LiveBattleSnapshot Snapshot,
    BattleCanvasLayout Layout,
    LayoutCalibration Calibration,
    int ClientWidth,
    int ClientHeight,
    float CurrentTimelineShiftX,
    float GlobalAlpha,
    OverlaySettings Settings);

/// <summary>
/// Pluggable overlay layer contract.
/// Currently hosts NoteCtBadgeLayer; future views (such as the deferred unified-axis timeline bar)
/// plug into the same layer list without modifying the reader or window host.
/// </summary>
public interface IOverlayLayer
{
    string Name { get; }
    bool Enabled { get; set; }
    void Render(Graphics graphics, OverlayRenderContext context);
}

public sealed class NoteCtBadgeLayer : IOverlayLayer
{
    public string Name => "노트 우측 상단 CT 배지";
    public bool Enabled { get; set; } = true;

    public void Render(Graphics g, OverlayRenderContext ctx)
    {
        if (!Enabled || ctx.GlobalAlpha <= 0.01f)
        {
            return;
        }

        var badges = LiveTimelineCalculator.BuildNoteBadges(ctx.Snapshot, ctx.Layout, ctx.CurrentTimelineShiftX);
        if (badges.Count == 0)
        {
            return;
        }

        float opacity = Math.Clamp(ctx.Settings.BadgeOpacity * ctx.GlobalAlpha, 0f, 1f);

        using var format = new StringFormat
        {
            Alignment = StringAlignment.Center,
            LineAlignment = StringAlignment.Center,
            FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.NoClip
        };

        // Draw translucent preview badges first so live character badges always remain cleanly on top.
        if (ctx.Settings.ShowShadowBadges)
        {
            foreach (var badge in badges)
            {
                if (badge.IsShadowPreview)
                {
                    DrawBadge(g, ctx, badge, opacity, format);
                }
            }
        }

        foreach (var badge in badges)
        {
            if (badge.IsShadowPreview)
            {
                continue;
            }

            if (badge.IsArrived && !ctx.Settings.ShowZeroBadge)
            {
                continue;
            }

            DrawBadge(g, ctx, badge, opacity, format);
        }
    }

    private static void DrawBadge(Graphics g, OverlayRenderContext ctx, LiveNoteBadgeInfo badge, float opacity, StringFormat format)
    {
        var (cx, cy, scale) = ctx.Layout.ProjectToClient(
            badge.CanvasX,
            badge.CanvasY,
            ctx.ClientWidth,
            ctx.ClientHeight,
            ctx.Calibration);

        float radius = Math.Max(7f, ctx.Layout.BadgeRadius * scale * ctx.Calibration.BadgeScale);
        float diameter = radius * 2f;

        bool shadow = badge.IsShadowPreview;
        int shadowAlpha = (int)Math.Round((shadow ? 70f : 125f) * opacity);
        int fillAlpha = (int)Math.Round((shadow ? 158f : 246f) * opacity);
        int ringAlpha = (int)Math.Round((shadow ? 215f : 255f) * opacity);
        int textAlpha = (int)Math.Round((shadow ? 232f : 255f) * opacity);

        // Soft drop shadow to separate cleanly from bright skill/unison glows.
        using (var shadowBrush = new SolidBrush(Color.FromArgb(shadowAlpha, 0, 0, 0)))
        {
            g.FillEllipse(shadowBrush, cx - radius + 1f, cy - radius + 1.5f, diameter, diameter);
        }

        // Opaque dark fill for live badges (covers game's >=23 badge); translucent dark fill for preview shadows.
        Color fillColor = shadow
            ? Color.FromArgb(fillAlpha, 22, 26, 38)
            : badge.IsArrived
                ? Color.FromArgb(fillAlpha, 34, 28, 12)
                : Color.FromArgb(fillAlpha, 18, 22, 32);
        using (var fillBrush = new SolidBrush(fillColor))
        {
            g.FillEllipse(fillBrush, cx - radius, cy - radius, diameter, diameter);
        }

        // Ring color:
        // - Shadow preview: dashed pink (Charge), dashed sky-cyan (Player restart), dashed amber-coral (Enemy knockback)
        // - Live badge: solid gold (arrived 0), solid coral-red (Enemy), solid sky-cyan (Player)
        Color ringColor = shadow
            ? badge.IsChargePreview
                ? Color.FromArgb(ringAlpha, 255, 132, 232)
                : badge.Side == LiveTeamSide.Enemy
                    ? Color.FromArgb(ringAlpha, 255, 158, 126)
                    : Color.FromArgb(ringAlpha, 124, 224, 255)
            : badge.IsArrived
                ? Color.FromArgb(ringAlpha, 255, 213, 79)
                : badge.Side == LiveTeamSide.Enemy
                    ? Color.FromArgb(ringAlpha, 255, 110, 128)
                    : Color.FromArgb(ringAlpha, 102, 217, 255);

        float penWidth = Math.Max(1.25f, (shadow ? 1.65f : 1.85f) * scale * ctx.Calibration.BadgeScale);
        using (var pen = new Pen(ringColor, penWidth))
        {
            if (shadow)
            {
                pen.DashPattern = [2.4f, 1.7f];
            }

            g.DrawEllipse(pen, cx - radius, cy - radius, diameter, diameter);
        }

        // Centered bold CT digits (auto-tightened slightly for 2-digit values 10..30).
        bool twoDigits = badge.DisplayText.Length >= 2;
        float fontPx = radius * (twoDigits ? 1.12f : 1.32f);
        using var font = new Font("Segoe UI", fontPx, FontStyle.Bold, GraphicsUnit.Pixel);
        Color textColor = !shadow && badge.IsArrived
            ? Color.FromArgb(textAlpha, 255, 245, 185)
            : Color.FromArgb(textAlpha, 255, 255, 255);
        using var textBrush = new SolidBrush(textColor);

        var textRect = new RectangleF(cx - radius - 2f, cy - radius + 0.4f, diameter + 4f, diameter);
        g.DrawString(badge.DisplayText, font, textBrush, textRect, format);
    }
}
