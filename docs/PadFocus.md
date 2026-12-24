# Moving through a screen with a gamepad

`src/NoZ.Engine/UI/ElementTree.PadFocus.cs`. The engine's UI is driven by the mouse; this lets a pad drive any screen built with it, with no change to the screen itself.

## Turning it on

The application sets `ElementTree.PadFocusEnabled` each frame (for example: a menu is open and the pad is the device in use, `Input.IsGamePad`). It is read by the next `UI.ProcessInput`, so it takes effect a frame later. While it is on, the mouse neither hovers nor presses (`HandleWidgetInput` returns early), and while the pad is the device in use the system cursor is hidden; the mouse moving switches the device back.

With `ElementTree.PadFocusKeys` as well, the arrow keys move the focus and Enter accepts, for a player without a pad; `StartPadFocus(id)` puts it on a widget (for example: on what the mouse last touched). A text box is then typed into with the keyboard and opens no keys on the screen.

## The focus

- **Targets**: the interactive widgets drawn last frame that hold no other widget (a card's button, not the card around it), not disabled, on screen, inside the open popup when there is one; a scroll list's own widget is no target. A widget whose first child is a `Track` is a slider. At most `MaxPadTargets` (256).
- **The screen** says each frame, while it is drawn, who it is: `ElementTree.PadScreen(screen, first, depth)`, any widget id of its own, the widget the focus starts on, and how many screens it was opened from (0: the first; Settings from the pause menu is 1). A screen newly opened starts on its first (one that still slides in from outside the window is waited for, `PadFirstWait` at most: nothing else is picked or pressed meanwhile); gone back to, on the widget it was left from. A focus whose widget is gone goes to the nearest there is. A screen that says nothing starts on its first target in draw order.
- **Moving**: the d-pad, or the left stick past `PadStickNav` (`PadStickMoves` off: the d-pad only, for a screen that shows the sticks). Held, it repeats after `PadRepeatDelay` every `PadRepeatInterval`, and every `PadRepeatFast` once held for `PadRepeatFastAfter`. A new press up or down past the last one goes round to the other end; held, it stops there. A direction already held when the focus comes on (the press that made the pad the device) only shows the focus.
- **In turn**: a screen of many small pictures says `inTurn` in its `PadScreen`: left and right then go through all its targets in the order they are drawn in, from row to row and from the last to the first. Up and down stay as they are.
- **Left and right as a value**: on a `UI.Slider` a press is one step of its own and held it runs, faster the longer (`PadSliderShare`: a share of its range a second, whatever the frame rate). Any other widget asks each frame, after it is drawn: `ElementTree.TakePadSide(id)` is -1, +1 or 0, and from then on left and right are its own (a choice, ON and OFF).
- **The step** (`PadNavigation.Next`): of the targets whose centre lies that way, the one with the least `gapAlong + 3 x gapAcross + 0.1 x centreAcross + 0.01 x along` (edge-to-edge gaps, 0 where they overlap): the next row's widget straight below beats a nearer one off to the side. One that lies beside (it overlaps along the way, and not across) counts only when nothing lies that way.
- **Showing it**: the focus gets the `Hovered` flag (and `HoverChanged` when it arrives), so the widget's own style shows it and its hover sound ticks. A `ButtonStyle` whose `Resolve` changes colours and `Scale` when hovered, with an `AnimationTime`, grows and turns by itself; what is around it doesn't move. A ring can be drawn round it too, over everything (`PadFocusRingWidth`, 0 for none; `PadFocusRingColor`, `PadFocusRingRadius`, `PadFocusRingMargin`), for styles that don't show it; a game draws none.
- **Pressing**: A gives the focus `Pressed` (a click) and is consumed, so nothing else hears it; held, `Down`.
- **Other buttons**: `ElementTree.TakePadPress(id, InputCode.GamepadX)` is true once when that button is pressed on the focused widget, and uses it up (for example: X puts a row back to its default). What isn't a widget's, a screen reads as any button (`Input.WasButtonPressed(InputCode.GamepadLeftShoulder)` for the page before).
- **Standing still**: while `ElementTree.PadFocusHeld` is on, the focus shows but neither moves nor presses, and `TakePadPress` hears nothing: the application waits for any button (for example: a new one for an action).
- **Scrolling**: the list the focus is in scrolls to show it, and the right stick scrolls it (`PadScrollSpeed`).

## Text

A pressed on a `UI.TextInput` opens keys on the screen for it (`src/NoZ.Engine/UI/UI.PadKeyboard.cs`). The application draws them after its screen, every frame, in its own look: `UI.PadKeyboard(style)`, true while they are open. It is called whether they are open or not: a box opens them only where the application called it in this frame or the last, so where nothing draws them A on a box does nothing and the focus moves on. A types the key in focus, X deletes (held: goes on), Y is a space, B or Menu is done; the box has the text as it is typed, no longer than `TextInputStyle.PadMaxLength`. They are a popup and a screen one deeper, so the focus stays in them and is back on the box after. While `UI.PadKeyboardOpen` an application that makes B its Esc must not. The keys, or the mouse, taken up: they close, and the box is typed into as ever.

## Reachable

`PadNavigation.Reachable` walks every up, down, left and right step from a start (breadth-first; a slider keeps left and right for itself) and counts what it reaches: a screen where it reaches every target has nothing only the mouse can reach. A game's `pad` query reports it per screen; its tests hold every menu to it.

Checked by the game's `PadFocusTests`: a tree of plain widgets, laid out and given a pad's buttons, nothing drawn.

Nothing here allocates but the text typed.

## The pad in play

Three pieces beside the focus, in `src/NoZ.Engine/Input`. The numbers and the words are the application's; none of them knows what a button does.

- **A stick's reading** (`PadStick.cs`): `Shape` takes off a radial dead zone and leans the direction to the nearest axis, so that a push sideways stays straight; `Look` is the view's turn over a frame's time (a `PadTurn`: the curve, the speeds, the quick turn when held out sideways), the same a second at any frame rate; `AsKeys` is the move, full on the bigger axis at full tilt any way.
- **The rumble** (`PadRumble.cs`): `Play(kind, rumble, now)` once when something happens, `Update(now, strength)` every frame, always: the motors get the strongest of what still runs. A `Rumble` is how strong each motor is, how long at full, when it is gone, how many times; `Rumble.Between` is one between two others. Each ends by itself; `Stop()` when it isn't play.
- **Fitting the zones** (`PadFit.cs`): `Start`, then `Update` with the raw sticks each frame until it is true; `PadFit.State` says what to ask of the player (let go, roll them round) and how it ended, and `MoveDeadZone`, `LookDeadZone` and `OuterZone` are `Shape`'s.
