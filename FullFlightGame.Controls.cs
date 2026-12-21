using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace AeroArena3D;

internal sealed partial class FullFlightGame
{
    private enum FlightControl { None, Forward, Brake, Left, Right, Fire }

    private static readonly (FlightControl Control, string Label)[] FlightControls =
    {
        (FlightControl.Forward, "ADELANTE"), (FlightControl.Brake, "FRENO"),
        (FlightControl.Left, "IZQUIERDA"), (FlightControl.Right, "DERECHA"),
        (FlightControl.Fire, "DISPARO")
    };

    private bool flightPointerMode;
    private FlightControl pressedFlightControl;

    private Rectangle GetFlightControlBounds(int index)
    {
        const int gap = 6;
        int width = Math.Min(104, Math.Max(60, (GraphicsDevice.Viewport.Width - 40) / FlightControls.Length - gap));
        int totalWidth = (width + gap) * FlightControls.Length - gap;
        return new Rectangle((GraphicsDevice.Viewport.Width - totalWidth) / 2 + index * (width + gap),
            GraphicsDevice.Viewport.Height - 55, width, 34);
    }

    private void UpdateFlightControlInput(KeyboardState keyboard, MouseState mouse)
    {
        if (keyboard.IsKeyDown(Keys.F3) && previousKeyboard.IsKeyUp(Keys.F3))
        {
            flightPointerMode = !flightPointerMode;
            IsMouseVisible = flightPointerMode;
            if (!flightPointerMode)
                ResetMouseLook(resetOrientation: false);
        }

        pressedFlightControl = FlightControl.None;
        if (!flightPointerMode || mouse.LeftButton != ButtonState.Pressed)
            return;
        var (width, height) = GetMouseSurfaceSize();
        int x = mouse.X * GraphicsDevice.Viewport.Width / Math.Max(1, width);
        int y = mouse.Y * GraphicsDevice.Viewport.Height / Math.Max(1, height);
        for (int i = 0; i < FlightControls.Length; i++)
        {
            if (GetFlightControlBounds(i).Contains(x, y))
            {
                pressedFlightControl = FlightControls[i].Control;
                break;
            }
        }
    }

    private void DrawFlightControls()
    {
        string hint = flightPointerMode ? "F3 VOLVER A APUNTAR" : "F3 ACTIVAR CURSOR";
        int y = GraphicsDevice.Viewport.Height - 70;
        DrawText(hint, (GraphicsDevice.Viewport.Width - hint.Length * 6) / 2, y, Rgb(190, 225, 240));
        for (int i = 0; i < FlightControls.Length; i++)
        {
            Rectangle bounds = GetFlightControlBounds(i);
            var (control, label) = FlightControls[i];
            bool selected = pressedFlightControl == control;
            DrawPanel(bounds, selected ? Rgba(40, 130, 156, 240) : Rgba(8, 23, 35, 220));
            DrawText(label, bounds.Center.X - label.Length * 3, bounds.Center.Y - 3,
                selected ? Color.White : Rgb(190, 225, 240));
        }
    }
}
