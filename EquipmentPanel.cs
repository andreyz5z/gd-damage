// The worn-equipment block. Unlike a bag this is not a grid: the game gives each
// slot a fixed place, so the panel draws named frames and puts each item inside
// its own frame at native size.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Gdc.Gui
{
    public class EquipmentSlot
    {
        // The slot caption is a key in `lang/<CODE>/equipment.txt`; resolve it
        // when displayed so language changes appear on the next repaint.
        public string LabelKey;
        public string Label { get { return Lang.T(LabelKey); } }
        public ItemView Item;
        public Rectangle Bounds;
        public string Group;         // "", "weapon1", "weapon2"
        public int Index;            // index inside its list in the save
        public string[] Accepts;     // record classes this slot takes
        public Image FrameImage;
        public bool IsWeapon { get { return Group != ""; } }

        public bool Takes(string itemClass)
        {
            if (Accepts == null || string.IsNullOrEmpty(itemClass)) return false;
            for (int i = 0; i < Accepts.Length; i++) if (Accepts[i] == itemClass) return true;
            return false;
        }
    }

    // Which record class goes in which slot. The save says nothing about this —
    // the item's own record does, in its class name (ArmorProtective_Head,
    // WeaponMelee_Sword2h and so on).
    public static class EquipRules
    {
        public static readonly string[] OneHanded = {
            "WeaponMelee_Axe", "WeaponMelee_Dagger", "WeaponMelee_Mace",
            "WeaponMelee_Scepter", "WeaponMelee_Sword", "WeaponHunting_Ranged1h" };

        public static readonly string[] TwoHanded = {
            "WeaponMelee_Axe2h", "WeaponMelee_Mace2h", "WeaponMelee_Sword2h",
            "WeaponMelee_Spear2h", "WeaponHunting_Ranged2h" };

        public static readonly string[] OffHand = { "WeaponArmor_Shield", "WeaponArmor_Offhand" };

        public static bool IsTwoHanded(string itemClass) { return Has(TwoHanded, itemClass); }

        static bool Has(string[] set, string value)
        {
            for (int i = 0; i < set.Length; i++) if (set[i] == value) return true;
            return false;
        }

        public static string[] Join(params string[][] sets)
        {
            List<string> all = new List<string>();
            foreach (string[] s in sets) all.AddRange(s);
            return all.ToArray();
        }
    }

    public class EquipmentClickEventArgs : EventArgs
    {
        public readonly EquipmentSlot Slot;
        public readonly MouseButtons Button;
        public EquipmentClickEventArgs(EquipmentSlot slot, MouseButtons button) { Slot = slot; Button = button; }
    }

    public class EquipmentPanel : Control
    {
        public const int PanelWidth = 358;
        public const int PanelHeight = 424;

        readonly List<EquipmentSlot> slots = new List<EquipmentSlot>();
        readonly Button weaponSwap = new Button();
        readonly ToolTip weaponSwapTip = new ToolTip();
        static readonly Rectangle CharacterBackdrop = new Rectangle(94, 122, 172, 245);
        Image swapUp, swapOver, swapDown, characterBackdrop;
        string activeWeaponGroup;
        EquipmentSlot hovered;

        public event EventHandler<ItemHoverEventArgs> ItemHovered;
        public event EventHandler<EquipmentClickEventArgs> SlotClicked;
        public event EventHandler WeaponSwapClicked;

        // The item in hand, and the owner's rule for whether a given slot would
        // take it. The panel only draws the answer; the rules live in MainForm,
        // which is the only place that can see both weapon hands at once.
        ItemView held;
        public Func<EquipmentSlot, bool> CanAccept;

        public ItemView Held
        {
            get { return held; }
            set { held = value; Invalidate(); }
        }

        public List<EquipmentSlot> Slots { get { return slots; } }

        public EquipmentPanel()
        {
            DoubleBuffered = true;
            BackColor = Color.FromArgb(24, 22, 20);
            Size = new Size(PanelWidth, PanelHeight);
            BuildSlots();
            weaponSwap.SetBounds(100, 16, 36, 36);
            weaponSwap.FlatStyle = FlatStyle.Flat;
            weaponSwap.FlatAppearance.BorderColor = Color.FromArgb(104, 87, 60);
            weaponSwap.ForeColor = Color.Wheat;
            weaponSwap.Text = "⇄";
            weaponSwap.Enabled = false;
            weaponSwap.Click += delegate { WeaponSwapClicked?.Invoke(this, EventArgs.Empty); };
            weaponSwap.MouseEnter += delegate { weaponSwap.Image = swapOver ?? swapUp; };
            weaponSwap.MouseLeave += delegate { weaponSwap.Image = swapUp; };
            weaponSwap.MouseDown += delegate { weaponSwap.Image = swapDown ?? swapOver ?? swapUp; };
            weaponSwap.MouseUp += delegate { weaponSwap.Image = swapOver ?? swapUp; };
            Controls.Add(weaponSwap);
            Disposed += delegate { weaponSwapTip.Dispose(); };
            SetActiveWeaponSet(null, false);
        }

        public void SetGame(GameData game)
        {
            const string root = "ui/character/character_";
            characterBackdrop = game?.SkillIcon(root + "characterviewbackground.tex");
            foreach (EquipmentSlot slot in slots)
            {
                string kind;
                if (slot.IsWeapon)
                    kind = slot.Index == 0 ? "handright" : "handleft";
                else
                {
                    kind = slot.LabelKey.Substring("equipment.".Length);
                    if (kind.StartsWith("ring", StringComparison.Ordinal)) kind = "fingers";
                }
                slot.FrameImage = game?.SkillIcon(root + "equipslot" + kind + ".tex");
            }
            swapUp = game?.SkillIcon(root + "buttonweaponswapup.tex");
            swapOver = game?.SkillIcon(root + "buttonweaponswapover.tex");
            swapDown = game?.SkillIcon(root + "buttonweaponswapdown.tex");
            weaponSwap.Image = swapUp;
            weaponSwap.Text = swapUp == null ? "⇄" : "";
            Invalidate();
        }

        public void SetActiveWeaponSet(string group, bool canSwap)
        {
            activeWeaponGroup = group;
            hovered = null;
            weaponSwap.Enabled = canSwap;
            string label = Lang.T("equipment.swapWeaponSet");
            if (group != null)
                label += " · " + Lang.T("equipment.activeWeaponSet", group == "weapon2" ? "II" : "I");
            weaponSwap.AccessibleName = label;
            weaponSwapTip.SetToolTip(weaponSwap, label);
            Invalidate();
        }

        void BuildSlots()
        {
            // Both weapon sets share the same two positions. Only the active pair is
            // drawn and accepts input. Keep jewelry near the central helmet.
            // Two weapon presets the character swaps between in game. The main
            // hand takes anything one- or two-handed; the off hand takes shields,
            // focus items and a second one-handed weapon for dual wielding.
            string[] mainHand = EquipRules.Join(EquipRules.OneHanded, EquipRules.TwoHanded);
            string[] offHand = EquipRules.Join(EquipRules.OffHand, EquipRules.OneHanded);

            Add("equipment.weapon1", 10, 12, 74, 143, "weapon1", 0, mainHand);
            Add("equipment.offhand1", 274, 12, 74, 143, "weapon1", 1, offHand);
            Add("equipment.weapon2", 10, 12, 74, 143, "weapon2", 0, mainHand);
            Add("equipment.offhand2", 274, 12, 74, 143, "weapon2", 1, offHand);

            Add("equipment.head", 145, 12, 68, 78, "", 0, "ArmorProtective_Head");
            Add("equipment.neck", 220, 12, 46, 50, "", 1, "ArmorJewelry_Amulet");
            Add("equipment.ring1", 94, 66, 46, 50, "", 6, "ArmorJewelry_Ring");
            Add("equipment.ring2", 220, 66, 46, 50, "", 7, "ArmorJewelry_Ring");

            Add("equipment.chest", 10, 162, 74, 113, "", 2, "ArmorProtective_Chest");
            Add("equipment.legs", 10, 282, 74, 113, "", 3, "ArmorProtective_Legs");
            Add("equipment.shoulders", 274, 162, 74, 81, "", 9, "ArmorProtective_Shoulders");
            Add("equipment.hands", 274, 249, 74, 81, "", 5, "ArmorProtective_Hands");
            Add("equipment.feet", 274, 336, 74, 81, "", 4, "ArmorProtective_Feet");
            Add("equipment.relic", 94, 374, 46, 44, "", 11, "ItemArtifact");
            Add("equipment.waist", 145, 374, 68, 44, "", 8, "ArmorProtective_Waist");
            Add("equipment.medal", 220, 374, 46, 44, "", 10, "ArmorJewelry_Medal");
        }

        void Add(string labelKey, int x, int y, int width, int height, string group, int index, params string[] accepts)
        {
            EquipmentSlot s = new EquipmentSlot();
            s.LabelKey = labelKey; s.Group = group; s.Index = index;
            s.Accepts = accepts;
            s.Bounds = new Rectangle(x, y, width, height);
            slots.Add(s);
        }

        public void SetCharacter(Func<string, int, ItemView> lookup)
        {
            foreach (EquipmentSlot s in slots) s.Item = lookup == null ? null : lookup(s.Group, s.Index);
            hovered = null;
            Invalidate();
        }

        public EquipmentSlot HitTest(Point p)
        {
            foreach (EquipmentSlot s in slots)
                if (IsVisible(s) && s.Bounds.Contains(p)) return s;
            return null;
        }

        bool IsVisible(EquipmentSlot slot)
        {
            return !slot.IsWeapon || slot.Group == (activeWeaponGroup ?? "weapon1");
        }

        public EquipmentSlot Find(string group, int index)
        {
            foreach (EquipmentSlot s in slots) if (s.Group == group && s.Index == index) return s;
            return null;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            EventHandler<EquipmentClickEventArgs> h = SlotClicked;
            if (h != null) h(this, new EquipmentClickEventArgs(HitTest(e.Location), e.Button));
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            EquipmentSlot s = HitTest(e.Location);
            if (s == hovered) return;
            hovered = s;
            Invalidate();
            if (held != null) return;   // no descriptions while an item is in hand
            EventHandler<ItemHoverEventArgs> h = ItemHovered;
            if (h != null) h(this, new ItemHoverEventArgs(s == null ? null : s.Item, PointToScreen(e.Location)));
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            hovered = null;
            Invalidate();
            EventHandler<ItemHoverEventArgs> h = ItemHovered;
            if (h != null) h(this, new ItemHoverEventArgs(null, Point.Empty));
        }

        // A two-handed sword's icon is 64x128, taller than the frame. Slots are
        // not a grid, so the picture is scaled down to fit instead of spilling
        // over its neighbours; anything that already fits is drawn pixel exact.
        static void DrawFitted(Graphics g, Image icon, Rectangle box)
        {
            if (icon == null) return;
            int w = icon.Width, h = icon.Height;
            if (w > box.Width || h > box.Height)
            {
                double k = Math.Min((double)box.Width / w, (double)box.Height / h);
                w = Math.Max(1, (int)(w * k));
                h = Math.Max(1, (int)(h * k));
            }
            g.DrawImage(icon, box.X + (box.Width - w) / 2, box.Y + (box.Height - h) / 2, w, h);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(BackColor);
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;

            using (Font label = new Font("Segoe UI", 7f))
            using (SolidBrush labelBrush = new SolidBrush(Color.FromArgb(120, 114, 104)))
            using (SolidBrush activeLabel = new SolidBrush(Color.Wheat))
            using (Pen frame = new Pen(Color.FromArgb(64, 58, 50)))
            using (Pen activeFrame = new Pen(Color.DarkGoldenrod, 2))
            using (SolidBrush empty = new SolidBrush(Color.FromArgb(34, 31, 28)))
            {
                g.FillRectangle(empty, CharacterBackdrop);
                if (characterBackdrop != null)
                    g.DrawImage(characterBackdrop, CharacterBackdrop);
                g.DrawRectangle(frame, CharacterBackdrop);

                foreach (EquipmentSlot s in slots)
                {
                    if (!IsVisible(s)) continue;
                    Rectangle box = s.Bounds;
                    Rectangle art = new Rectangle(box.X, box.Y, box.Width, box.Height - 13);
                    g.FillRectangle(empty, art);
                    bool active = s.IsWeapon && s.Group == activeWeaponGroup;

                    if (s.Item != null)
                    {
                        using (SolidBrush tint = new SolidBrush(InventoryGrid.QualityColor(s.Item.Classification)))
                            g.FillRectangle(tint, art);
                        DrawFitted(g, s.Item.Icon, art);
                    }
                    else
                        DrawFitted(g, s.FrameImage, art);

                    // With an item in hand every slot says whether it would take
                    // it, so a two-hander with a shield already worn is refused
                    // before the click rather than after.
                    Pen outline = s == hovered ? Pens.Goldenrod : active ? activeFrame : frame;
                    // The slot the item was taken from is left alone: it is not a
                    // destination, and clicking it just puts the item back.
                    if (held != null && s.Item != held)
                    {
                        bool ok = CanAccept != null && CanAccept(s);
                        using (SolidBrush wash = new SolidBrush(ok
                                   ? Color.FromArgb(70, 120, 220, 120)
                                   : Color.FromArgb(70, 220, 100, 100)))
                            g.FillRectangle(wash, art);
                        if (s == hovered)
                        {
                            if (ok) DrawFitted(g, held.Icon, art);
                            using (Pen p = new Pen(ok ? Color.LimeGreen : Color.OrangeRed, 2))
                                g.DrawRectangle(p, art.X + 1, art.Y + 1, art.Width - 2, art.Height - 2);
                            outline = null;
                        }
                    }

                    if (outline != null) g.DrawRectangle(outline, art);
                    g.DrawString(s.Label, label, active ? activeLabel : labelBrush, box.X + 1, box.Bottom - 13);
                }
            }
        }
    }

    public class ItemHoverEventArgs : EventArgs
    {
        public readonly ItemView Item;
        public readonly Point ScreenPoint;
        public ItemHoverEventArgs(ItemView item, Point screenPoint) { Item = item; ScreenPoint = screenPoint; }
    }
}
