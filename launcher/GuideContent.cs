using System.Drawing;

namespace SHDVRInstaller
{
    /// <summary>
    /// What the controls guide says and draws. Keep it in step with the VR profile's scripts:
    /// RightHand.lua (right grip, holster, torch), ZZ_Melee_BETA.lua (left grip and trigger), ZZ_Grab.lua,
    /// ZZ_Reload.lua, GestureDPad.lua (D-pad gesture, Psygate chord), UIPeek_9.lua (peek), ZZ_Sprint.lua.
    /// UEVR's remap puts the game's X (reload) on the B button and the game's B on X.
    /// </summary>
    static class GuideContent
    {
        // Out of the guide for now (2026-10-21), content kept below to bring back: the Reloading page
        // (new GesturesPage("Reloading", null, Release, Insert, Lock) { MatchHeight = controllers }), Hands (Grab, Punch, Holster, Sheathe),
        // Melee weapons (Sword, PowerFist, ClawsAndHammer, Shield), and Psygate / Sprint on Interface and movement.
        public static GuidePage[] Pages()
        {
            var controllers = new ControllersPage("Controllers", "Gestures are on the other pages.", Left, Right);
            return new GuidePage[]
            {
                controllers,
                new GesturesPage("Interface and movement",
                    "Alerts show up by themselves: messages, relics, low armour, a squadmate in the red, a jammed weapon. The rest of the HUD waits for a peek.",
                    Peek, DPad, Orders, Torch),
            };
        }

        // ------------------------------------------------------------ controllers

        static readonly Callout[] Left =
        {
            new Callout("trigger", "Left Trigger", "Armed – Power Weapon (Press)\nUnarmed – Fist (Hold)"),
            new Callout("stick", "Left Stick", "Move\nSprint (Press)"),
            new Callout("menu", "Menu", "Pause"),
            new Callout("bottom", "X", "Ability 1"),
            new Callout("top", "Y", "Ability 2"),
            new Callout("pair", "X + Y", "Ability 3"),
            new Callout("thumbrest", "Left Thumbrest", "Change Grip (Swipe)\nPsygate (Hold + Right Thumbrest)"),
            new Callout("grip", "Left Grip", "Armed – Parry (Hold), Sheathe Weapon (Press, Left shoulder)\n" +
                "Unarmed – Grab (Hold), Unsheathe Weapon (Press, Left shoulder)\nGrab Ammo (Hold, Left hip), Rack Slide (Hold, Gun's right side)"),
        };

        static readonly Callout[] Right =
        {
            new Callout("trigger", "Right Trigger", "Armed – Fire\nUnarmed – Fist (Hold)"),
            new Callout("stick", "Right Stick", "Turn (Left/Right)\nOcculobe Enhancement System (Press)\nCommand Wheel Select, Pan Map"),
            new Callout("top", "B", "Reload"),
            new Callout("bottom", "A", "Interact / Confirm"),
            new Callout("thumbrest", "Right Thumbrest", "Psygate (Hold + Left Thumbrest)"),
            new Callout("grip", "Right Grip", "Command Wheel (Hold)\nHolster bolters (Press, Right hip)"),
        };

        static string[] L(params string[] parts) => parts;

        static Step S(string caption, System.Action<Sketch> draw) => new Step(caption, draw);

        // ------------------------------------------------------------ reloading

        /// <summary>Left hand to the left hip, grip pressed.</summary>
        static void HipTake(Sketch s)
        {
            var f = s.Body(50, 6, 0.92f);
            var hip = f.Hip(true);
            s.Zone(hip, 8);
            s.Arm(f, true, hip, 190, "grip");
            s.Badge(s.P(17, 72), "GRIP");
        }

        /// <summary>A first-person picture (art\reload, made by reload_gen.py) with the weapon it shows under it.</summary>
        static Step Shot(string caption, string picture) => new Step(caption, s => s.Picture(ControllerArt.Picture(picture)));

        static readonly Gesture Release = new Gesture("Release magazine/ammo belt/tank", null, null,
            Shot("Bolters", "reload-release-bolter.jpg"),
            Shot("Assault Cannon", "reload-release-cannon.jpg"),
            Shot("Heavy Flamer", "reload-release-flamer.jpg")) { Number = "1", Input = "(B) Button" };

        static readonly Gesture Insert = new Gesture("Grab replacement magazine/ammo belt/tank, Insert", null, null,
            Shot("Bolters", "reload-insert-bolter.jpg"),
            Shot("Assault Cannon", "reload-insert-cannon.jpg"),
            Shot("Heavy Flamer", "reload-insert-flamer.jpg")) { Number = "2", Input = "Left Grip (Hold, Left hip)" };

        static readonly Gesture Lock = new Gesture("Bolters and Cannons: Rack slide (gun's right side)\nHeavy Flamer: Twist to lock (fuel tank)", null, null,
            Shot("Bolters – Rack slide", "reload-lock-bolter.jpg"),
            Shot("Assault Cannon – Rack slide", "reload-lock-cannon.jpg"),
            Shot("Heavy Flamer – Twist to lock", "reload-lock-flamer.jpg")) { Number = "3", Input = "Left Grip (Hold)" };

        // ------------------------------------------------------------ hands

        static readonly Gesture Grab = new Gesture("Grab, slam, crush, throw",
            "Live genestealers and hybrids. You can hold one in each hand; it squirms but can't get away.",
            "Broodlords and Aberrants are too big, and bodies on the floor can't be picked up.",
            S("Hold the grip within reach of a genestealer (about 40 cm). Keep holding to carry it.", s =>
            {
                s.Stealer(s.P(70, 46), 46);
                s.Hand(s.P(26, 52), 22, true, 75, L("grip"));
                s.Arrow(s.P(36, 38), s.P(52, 36));
                s.Badge(s.P(62, 10), "HOLD GRIP");
            }),
            S("Slam it hard into a wall or the floor.", s =>
            {
                s.Wall(new RectangleF(84, 0, 16, 80));
                s.Stealer(s.P(68, 40), 36, 20);
                s.Burst(s.P(83, 28), 7);
                s.Hand(s.P(44, 52), 20, true, 70, L("grip"));
                s.Arrow(s.P(8, 64), s.P(34, 58), 0.1f);
            }),
            S("Or hold the trigger for half a second to crush it.", s =>
            {
                s.Stealer(s.P(62, 44), 42, 8);
                s.Hand(s.P(34, 54), 22, true, 70, L("grip", "trigger"));
                s.Burst(s.P(50, 32), 6);
                s.Badge(s.P(64, 10), "TRIGGER ½ s");
            }),
            S("Let go mid-swing to throw it. Let go slowly to drop it.", s =>
            {
                s.Hand(s.P(20, 60), 20, true, 60);
                s.Arrow(s.P(30, 46), s.P(70, 24), 0.25f, dashed: true);
                s.Stealer(s.P(82, 28), 30, -35);
                s.Badge(s.P(50, 74), "LET GO");
            }));

        static readonly Gesture Punch = new Gesture("Punch",
            "Hold the trigger to make a fist and hit hard. The enemy flies the way your fist travels: a hook or a backhand sends it sideways.",
            "A punch never kills on its own, but the wall at the end of the flight does. A fist to the head can knock it off.",
            S("Hold the trigger: a fist.", s =>
            {
                s.Hand(s.P(50, 46), 46, true, 0, L("trigger"));
                s.Badge(s.P(50, 8), "HOLD TRIGGER");
            }),
            S("Hit fast: it flies and knocks the others over.", s =>
            {
                s.Hand(s.P(24, 54), 22, true, 80, L("trigger"));
                s.Arrow(s.P(6, 40), s.P(40, 40));
                s.Burst(s.P(50, 38), 6);
                s.Stealer(s.P(70, 36), 32, -20);
                s.Arrow(s.P(80, 30), s.P(96, 16), dashed: true);
            }),
            S("Aim for the head.", s =>
            {
                s.Stealer(s.P(64, 48), 46);
                s.Hand(s.P(26, 40), 20, true, 95, L("trigger"));
                s.Arrow(s.P(6, 28), s.P(36, 30));
                s.Burst(s.P(50, 36), 7);
            }));

        static readonly Gesture Holster = new Gesture("Holster the bolter",
            "Frees the right hand to grab and punch. Storm Bolter, Mk II, Hellfire and Redemption; the heavy weapons stay in hand.",
            "You can also reach across to your left hip with the right hand.",
            S("Right hand at your hip, controller pointing at the floor, press the grip. Do it again to draw.", s =>
            {
                var f = s.Body(50, 6, 0.92f);
                var hip = f.Hip(false);
                s.Zone(hip, 8);
                s.Arm(f, false, hip, 180, "grip");
                s.Badge(s.P(83, 72), "GRIP");
            }),
            S("Holstered: the grip grabs and the trigger punches.", s =>
            {
                s.Stealer(s.P(70, 46), 44);
                s.Hand(s.P(30, 52), 24, false, 75, L("grip", "trigger"));
            }));

        static readonly Gesture Sheathe = new Gesture("Put a left-hand weapon away",
            "The Force Sword, Force Axe and Storm Shield go on your back. The Power Fist and Lightning Claws stay on.",
            null,
            S("Left hand behind your head, press the grip. Do it again to draw.", s =>
            {
                var f = s.Body(50, 14, 0.85f);
                var at = f.BehindHead(true);
                s.Zone(at, 8);
                s.Arm(f, true, at, -30, "grip");
                s.Badge(s.P(17, 72), "GRIP");
            }),
            S("With the weapon away, the left hand grabs and punches.", s =>
            {
                s.Stealer(s.P(70, 46), 44);
                s.Hand(s.P(30, 52), 24, true, 75, L("grip", "trigger"));
            }));

        // ------------------------------------------------------------ melee weapons

        static readonly Gesture Sword = new Gesture("Force Sword and Force Axe",
            "Swing to attack. Hold the trigger to set the sword alight: its kills burn.",
            "Force Axe: the brush chokes up on the haft; a butt-first thrust jabs (choked up, it impales); driving the head forward stuns.",
            S("Swing hard. Trigger held: fire.", s =>
            {
                s.Turn(s.P(30, 70), 48, -112, 78);
                s.Sword(s.P(30, 64), 56, -62, lit: true);
                s.Hand(s.P(30, 64), 18, true, 28, L("trigger"));
            }),
            S("Thrust point-first, hard: impale. Flick hard to throw the body off.", s =>
            {
                s.Stealer(s.P(76, 44), 40);
                s.Sword(s.P(20, 46), 64, 0);
                s.Hand(s.P(20, 46), 18, true, 90);
                s.Arrow(s.P(8, 64), s.P(40, 64));
                s.Burst(s.P(70, 44), 5);
            }),
            S("Brush the left thumbrest: reverse grip. Brush again to flip back.", s =>
            {
                s.Hand(s.P(50, 42), 56, true, 0, L("thumbrest"));
                s.Arrow(s.P(54, 52), s.P(76, 45), -0.25f);
                s.Badge(s.P(78, 12), "BRUSH");
            }),
            S("Drive the pommel into an enemy: it is stunned for 2.5 s.", s =>
            {
                s.Stealer(s.P(80, 46), 40);
                s.Sword(s.P(46, 46), 52, 180);
                s.Hand(s.P(46, 46), 18, true, -90);
                s.Arrow(s.P(30, 66), s.P(58, 66));
                s.Burst(s.P(60, 44), 5);
                s.Badge(s.P(66, 12), "STUN 2.5 s");
            }));

        static readonly Gesture PowerFist = new Gesture("Power Fist",
            "Punch forward, backhand out to your left, smash down or uppercut. Moves back toward your body don't count. The grip always grabs.",
            null,
            S("Trigger: power the fist.", s =>
            {
                s.Bolt(s.P(26, 22), s.P(38, 36), 1);
                s.Bolt(s.P(74, 24), s.P(62, 38), 2);
                s.Bolt(s.P(28, 66), s.P(38, 54), 3);
                s.Hand(s.P(50, 46), 44, true, 0, L("trigger"));
                s.Badge(s.P(50, 8), "TRIGGER");
            }),
            S("Forward, smash or uppercut (seen from the side). The backhand goes out to your left.", s =>
            {
                s.Hand(s.P(40, 46), 20, true, 90, L("trigger"));
                s.Arrow(s.P(56, 40), s.P(90, 40));
                s.Arrow(s.P(40, 26), s.P(40, 6));
                s.Arrow(s.P(40, 56), s.P(40, 76));
                s.Badge(s.P(76, 28), "FORWARD", false);
                s.Badge(s.P(64, 10), "UPPERCUT", false);
                s.Badge(s.P(62, 70), "SMASH", false);
            }),
            S("The uppercut throws the enemy into the air.", s =>
            {
                s.Hand(s.P(40, 66), 20, true, 0, L("trigger"));
                s.Arrow(s.P(28, 76), s.P(28, 40));
                s.Burst(s.P(52, 40), 6);
                s.Stealer(s.P(66, 22), 28, -25);
                s.Arrow(s.P(78, 22), s.P(84, 4), dashed: true);
            }));

        static readonly Gesture ClawsAndHammer = new Gesture("Lightning Claws and Thunder Hammer",
            "Claws: hits land on contact, so rake through fast. Hammer: swing, or thrust the head forward to launch the enemy. Hold the trigger to charge either with lightning.",
            null,
            S("Claws: rake fast through the enemy.", s =>
            {
                s.Stealer(s.P(76, 46), 40);
                s.Claws(s.P(34, 46), 38, -6);
                s.Hand(s.P(26, 50), 20, true, 84);
                s.Arrow(s.P(18, 70), s.P(88, 62), dashed: true);
            }),
            S("Hold the trigger: lightning.", s =>
            {
                s.Claws(s.P(46, 44), 44, -6, lit: true);
                s.Bolt(s.P(50, 38), s.P(86, 30), 4);
                s.Bolt(s.P(52, 48), s.P(88, 46), 5);
                s.Hand(s.P(36, 48), 22, true, 84, L("trigger"));
            }),
            S("Hammer: thrust the head forward to launch it.", s =>
            {
                s.Hammer(s.P(24, 50), 42, 0);
                s.Hand(s.P(24, 50), 18, false, 90);
                s.Arrow(s.P(10, 68), s.P(44, 68));
                s.Burst(s.P(70, 46), 6);
                s.Stealer(s.P(84, 28), 26, -30);
            }));

        static readonly Gesture Shield = new Gesture("Storm Shield",
            "Blocking is about where the shield is: a blow that would pass through it doesn't hurt.",
            "Lead with the rim to punch with the edge: a hit to the head kills.",
            S("Keep it between you and the claws.", s =>
            {
                s.Stealer(s.P(76, 46), 40);
                s.Shield(s.P(42, 42), 34);
                s.Burst(s.P(60, 36), 6);
            }),
            S("Swing it out to your left: bash. Time it with an attack to parry and stun.", s =>
            {
                s.Stealer(s.P(18, 44), 34, faceRight: true);
                s.Shield(s.P(60, 42), 30);
                s.Arrow(s.P(76, 68), s.P(36, 68));
                s.Badge(s.P(80, 12), "BASH");
            }));

        // ------------------------------------------------------------ interface and movement

        static readonly Gesture Peek = new Gesture("Peek at the HUD",
            "No button: hold the right controller beside your right ear for a moment. The HUD stays up until you move your hand away.",
            null,
            S("Right controller beside your ear for a quarter of a second.", s =>
            {
                var f = s.Body(50, 12, 0.9f);
                var at = f.HeadSide(false);
                at = new PointF(at.X + 2 * s.K, at.Y);
                s.Zone(at, 9);
                s.Arm(f, false, at, 10);
                s.Badge(s.P(84, 12), "¼ s");
            }),
            S("The HUD and the objective marker show.", s => s.Hud(s.P(50, 40), 66, 40)));

        static readonly Gesture DPad = new Gesture("Gesture D-pad",
            "The Quest controllers have no D-pad, so you draw one with the right controller.",
            null,
            S("Touch the right thumbrest (or hold the right grip).", s =>
            {
                s.Hand(s.P(50, 44), 56, false, 0, L("thumbrest"));
                s.Badge(s.P(50, 8), "TOUCH");
            }),
            S("Move the controller 8 cm up, down, left or right. Let go before the next one.", s =>
            {
                s.Hand(s.P(50, 46), 26, false, 0, L("thumbrest"));
                s.Arrow(s.P(50, 30), s.P(50, 6));
                s.Arrow(s.P(50, 62), s.P(50, 77));
                s.Arrow(s.P(37, 46), s.P(14, 46));
                s.Arrow(s.P(63, 46), s.P(86, 46));
                s.Badge(s.P(80, 12), "8 cm", false);
            }));

        static readonly Gesture Orders = new Gesture("Orders",
            "Your squad takes orders from the wheel.",
            null,
            S("Hold the right grip: the order wheel opens.", s =>
            {
                s.Hand(s.P(50, 44), 56, false, 0, L("grip"));
                s.Badge(s.P(50, 8), "HOLD GRIP");
            }),
            S("Push the right thumbstick toward an order.", s =>
            {
                s.Wheel(s.P(50, 40), 32, 6, 1);
                s.Arrow(s.P(50, 40), s.P(66, 28));
            }),
            S("Healing order: move the controller up or down to choose Brother Nahum or Brother Barachiel.", s =>
            {
                s.Hand(s.P(50, 46), 26, false, 0, L("grip"));
                s.Arrow(s.P(50, 30), s.P(50, 6));
                s.Arrow(s.P(50, 62), s.P(50, 77));
            }));

        static readonly Gesture Psygate = new Gesture("Psygate",
            "Opens the Psygate.",
            null,
            S("Hold both thumbrests for a quarter of a second (or the left thumbrest and the right grip).", s =>
            {
                s.Hand(s.P(28, 46), 44, true, 0, L("thumbrest"));
                s.Hand(s.P(72, 46), 44, false, 0, L("thumbrest"));
                s.Badge(s.P(50, 8), "¼ s");
            }));

        static readonly Gesture Torch = new Gesture("Torch",
            "The torch is on your helmet and shines where you look.",
            null,
            S("Right hand up over your head, press the grip. Again to switch it off.", s =>
            {
                var f = s.Body(50, 24, 0.75f);
                var at = f.Overhead(false);
                s.Zone(at, 8);
                s.Arm(f, false, at, 0, "grip");
                s.Badge(s.P(84, 12), "GRIP");
            }));

        static readonly Gesture Sprint = new Gesture("Thruster sprint",
            "Ram genestealers at speed to plough through them; the big ones stop you. Hit a wall hard and the engine stalls.",
            null,
            S("Push the left thumbstick forward and click it.", s =>
            {
                s.Hand(s.P(50, 52), 56, true, 0, L("stick"));
                s.Arrow(s.P(52, 23), s.P(52, 6));
                s.Badge(s.P(80, 12), "CLICK");
            }),
            S("Lean the stick to steer. The right stick turns slowly while you sprint.", s =>
            {
                s.Arrow(s.P(10, 46), s.P(56, 46));
                s.Burst(s.P(62, 44), 6);
                s.Stealer(s.P(80, 26), 26, -30);
            }),
            S("Click again, or let go of the stick, to stop. Pull it back to brake.", s =>
            {
                s.Hand(s.P(50, 52), 56, true, 0, L("stick"));
                s.Arrow(s.P(36, 18), s.P(36, 38));
                s.Badge(s.P(80, 12), "BRAKE");
            }));
    }
}
