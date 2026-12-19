using System;
using System.Collections.Generic;
using System.Linq;

using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using Mag_ACClient.Core.Creation;
using Mag_ACClient.Rendering;
using Mag_ACClient.Ui;

namespace Mag_ACClient.Screens
{
    /// <summary>
    /// Character creation: a page for each kind of choice, a list of the pages down the left, and Back and Next along the bottom.
    /// The choices and what they cost are the <see cref="CharacterCreator"/>'s, which reads them from the dat file.
    /// </summary>
    internal sealed class CharacterCreationScreen
    {
        private const string NameField = "create/name";

        // retail: gmCharGenMainUI offers the fourth heritage and the fourth town only to an account with the Throne of Destiny expansion.
        private const HeritageGroup ExpansionHeritage = HeritageGroup.Viamontian;
        private const int ExpansionTown = 3;

        private static readonly (CreationStep Step, string Title)[] Pages =
        {
            (CreationStep.Heritage, "Heritage"),
            (CreationStep.Looks, "Looks"),
            (CreationStep.Profession, "Profession"),
            (CreationStep.Skills, "Skills"),
            (CreationStep.Town, "Town"),
            (CreationStep.Review, "Name and review"),
        };

        private readonly CharacterCreator creator;
        private readonly bool hasExpansion;

        private string typedName = "";
        private bool confirmingCredits;

        public CharacterCreationScreen(CharacterCreator creator, bool hasExpansion)
        {
            this.creator = creator;
            this.hasExpansion = hasExpansion;
        }

        public CharacterCreator Creator => creator;

        public CreationStep Step { get; private set; }

        /// <summary>
        /// Why the server refused the character, shown on the last page, or null.
        /// </summary>
        public string Refusal { get; set; }

        public CreationAction Draw(UiContext ui, RectF area)
        {
            var action = CreationAction.None;
            ui.Enabled = !confirmingCredits;

            var frame = new Area(area.Centered(Math.Min(area.Width - 2 * Theme.Padding, 1100), area.Height - 2 * Theme.Padding));
            ui.Label(frame.Top(44, Theme.Gap), "New character", ui.Fonts.Large);

            var bottom = new Area(frame.Bottom(Theme.ButtonHeight, Theme.Gap));
            var steps = VisibleSteps();
            var place = steps.IndexOf(Step);

            if (ui.Button("create/cancel", bottom.Left(120), "Cancel") || (ui.Enabled && ui.Input.Take(UiKey.Escape)))
                action = CreationAction.Cancel;

            if (Step == CreationStep.Review)
            {
                if (ui.Button("create/finish", bottom.Right(150, Theme.Gap), "Create", enabled: creator.Name.Length > 0, kind: ButtonKind.Primary))
                {
                    // retail: gmCharGenMainUI::DoFinish warns before it sends a character with attribute credits left over.
                    if (creator.RemainingAttributeCredits > 0)
                        confirmingCredits = true;
                    else
                        action = CreationAction.Create;
                }
            }
            else if (ui.Button("create/next", bottom.Right(150, Theme.Gap), "Next", kind: ButtonKind.Primary))
            {
                GoTo(steps[place + 1], ui);
            }

            if (ui.Button("create/back", bottom.Right(120), "Back", enabled: place > 0))
                GoTo(steps[place - 1], ui);

            var sidebar = frame.Left(210, Theme.Gap);
            ui.Panel(sidebar);
            var entries = new Area(sidebar.Inset(1, 6));

            for (var i = 0; i < steps.Count; i++)
            {
                var row = entries.Top(38);
                if (ui.Row("create/step/" + i, row, steps[i] == Step))
                    GoTo(steps[i], ui);

                ui.Label(row.Inset(14, 0), $"{i + 1}   {Pages.First(page => page.Step == steps[i]).Title}", color: steps[i] == Step ? Theme.Text : Theme.DimText);
            }

            var page = frame.Rest;
            ui.Panel(page);
            var inside = page.Inset(Theme.Padding * 1.5f);

            switch (Step)
            {
                case CreationStep.Heritage: DrawHeritage(ui, inside); break;
                case CreationStep.Looks: DrawLooks(ui, inside); break;
                case CreationStep.Profession: DrawProfession(ui, inside); break;
                case CreationStep.Skills: DrawSkills(ui, inside); break;
                case CreationStep.Town: DrawTown(ui, inside); break;
                default: DrawReview(ui, inside); break;
            }

            if (confirmingCredits && DrawCreditWarning(ui, area))
                action = CreationAction.Create;

            ui.Enabled = true;
            return action;
        }

        /// <summary>
        /// Goes to the last page, where a refusal is shown and the name can be changed.
        /// </summary>
        public void ShowReview(UiContext ui)
        {
            GoTo(CreationStep.Review, ui);
        }

        // retail: gmCharGenMainUI leaves out the profession, skill and town pages for the heritages that have none to choose.
        private List<CreationStep> VisibleSteps()
        {
            var steps = new List<CreationStep>();

            foreach (var page in Pages)
            {
                if (!creator.IsOlthoi || page.Step == CreationStep.Heritage || page.Step == CreationStep.Looks || page.Step == CreationStep.Review)
                    steps.Add(page.Step);
            }

            return steps;
        }

        private void GoTo(CreationStep step, UiContext ui)
        {
            Step = step;
            if (step == CreationStep.Review)
                ui.Focus(NameField);
        }

        private void DrawHeritage(UiContext ui, RectF area)
        {
            var columns = new Area(area);
            var list = new Area(columns.Left(300, Theme.Gap * 3));

            foreach (var heritage in creator.Heritages)
            {
                var allowed = hasExpansion || heritage.Id != ExpansionHeritage;
                var row = list.Top(34);

                if (ui.Row("heritage/" + heritage.Id, row, heritage.Id == creator.Heritage, allowed))
                {
                    creator.SetHeritage(heritage.Id);
                    if (!VisibleSteps().Contains(Step))
                        Step = CreationStep.Heritage;
                }

                ui.Label(row.Inset(14, 0), heritage.Name, color: allowed ? Theme.Text : Theme.FaintText);
            }

            var facts = new Area(columns.Rest);
            ui.Label(facts.Top(34, Theme.Gap), creator.Heritages.First(heritage => heritage.Id == creator.Heritage).Name, ui.Fonts.Large);
            Fact(ui, facts.Top(26), "Attribute credits", creator.AttributeCredits.ToString());
            Fact(ui, facts.Top(26), "Skill credits", creator.SkillCredits.ToString());

            var towns = creator.StartAreas;
            if (towns.Count > 0)
                Fact(ui, facts.Top(26), "Home town", towns[0].Name);

            var free = creator.Skills.Where(skill => skill.Level >= SkillAdvancementClass.Trained).Select(skill => skill.Name).ToList();
            if (free.Count > 0)
            {
                facts.Top(Theme.Gap);
                ui.Label(facts.Top(26), "Starts trained in", color: Theme.DimText);
                ui.Paragraph(facts.Rest, string.Join(", ", free));
            }

            if (creator.IsOlthoi)
                ui.Paragraph(facts.Bottom(44), "This heritage has no profession, skills or town to choose. Making one hasn't been tried against a server.", ui.Fonts.Small, Theme.Warning);
        }

        private void DrawLooks(UiContext ui, RectF area)
        {
            var rows = new Area(area);
            const float rowHeight = 36;

            var gender = new Area(rows.Top(rowHeight, Theme.Gap));
            ui.Label(gender.Left(150), "Gender", color: Theme.DimText);
            foreach (var choice in creator.Genders)
            {
                if (ui.Button("gender/" + choice.Id, gender.Left(110, Theme.Gap).Inset(0, 2), choice.Name, kind: choice.Id == creator.Gender ? ButtonKind.Primary : ButtonKind.Normal))
                    creator.SetGender(choice.Id);
            }

            if (ui.Button("looks/random", gender.Right(170).Inset(0, 2), "Randomize looks"))
                creator.RandomizeAppearance();

            Feature(ui, rows.Top(rowHeight), "Hair style", AppearanceFeature.HairStyle);
            var hair = Feature(ui, rows.Top(rowHeight), "Hair color", AppearanceFeature.HairColor);
            ui.Swatch(hair.Left(28, Theme.Gap).Inset(0, 5), Color.Rgb(creator.HairColor));
            creator.SetHairShade(Shade(ui, "shade/hair", hair, creator.HairShade));

            Feature(ui, rows.Top(rowHeight), "Eyes", AppearanceFeature.Eyes);
            var eyes = Feature(ui, rows.Top(rowHeight), "Eye color", AppearanceFeature.EyeColor);
            ui.Swatch(eyes.Left(28).Inset(0, 5), Color.Rgb(creator.EyeColor));

            Feature(ui, rows.Top(rowHeight), "Nose", AppearanceFeature.Nose);
            Feature(ui, rows.Top(rowHeight, Theme.Gap), "Mouth", AppearanceFeature.Mouth);

            var skin = new Area(rows.Top(rowHeight, Theme.Gap * 2));
            ui.Label(skin.Left(150), "Skin", color: Theme.DimText);
            skin.Left(210 + Theme.Gap);
            ui.Swatch(skin.Left(28, Theme.Gap).Inset(0, 5), Color.Rgb(creator.SkinColor));
            creator.SetSkinShade(Shade(ui, "shade/skin", skin, creator.SkinShade));

            Garment(ui, rows.Top(rowHeight), "Headgear", GearSlot.Headgear);
            Garment(ui, rows.Top(rowHeight), "Shirt", GearSlot.Shirt);
            Garment(ui, rows.Top(rowHeight), "Trousers", GearSlot.Trousers);
            Garment(ui, rows.Top(rowHeight), "Footwear", GearSlot.Footwear);

            ui.Label(rows.Bottom(22), "The character isn't drawn yet, so the face and hair are chosen by number.", ui.Fonts.Small, Theme.FaintText);
        }

        // A row for one feature: its name, and a number to step through. Returns what is left of the row.
        private Area Feature(UiContext ui, RectF rect, string title, AppearanceFeature feature)
        {
            var row = new Area(rect);
            ui.Label(row.Left(150), title, color: Theme.DimText);

            var count = creator.FeatureCount(feature);
            var step = Stepper(ui, "feature/" + feature, row.Left(210, Theme.Gap), count == 0 ? "none" : $"{creator.GetFeature(feature) + 1} of {count}");
            if (step != 0)
                creator.SetFeature(feature, creator.GetFeature(feature) + step);

            return row;
        }

        private void Garment(UiContext ui, RectF rect, string title, GearSlot slot)
        {
            var row = new Area(rect);
            ui.Label(row.Left(150), title, color: Theme.DimText);

            var step = Stepper(ui, "gear/" + slot, row.Left(210, Theme.Gap), creator.GearStyleName(slot) ?? "None");
            if (step != 0)
                creator.SetGearStyle(slot, creator.GetGearStyle(slot) + step);

            var colors = creator.GearColors(slot);
            for (var i = 0; i < colors.Count; i++)
            {
                var swatch = row.Left(24, 4).Inset(0, 6);
                ui.Swatch(swatch, Color.Rgb(creator.GearColorPreview(slot, i)), i == creator.GetGearColor(slot));

                if (ui.Hovering(swatch) && ui.Input.MousePressed)
                    creator.SetGearColor(slot, i);
            }

            if (colors.Count > 0)
            {
                row.Left(Theme.Gap);
                creator.SetGearShade(slot, Shade(ui, "shade/" + slot, row, creator.GetGearShade(slot)));
            }
        }

        // A slider for a shade, in what is left of a row.
        private static double Shade(UiContext ui, string id, Area row, double shade)
        {
            ui.Label(row.Left(52), "Shade", ui.Fonts.Small, Theme.FaintText);
            var track = row.Left(Math.Min(180, row.Rest.Width)).Inset(6, 4);
            var moved = ui.Slider(id, track, (float)shade);

            // The value is kept as it is unless the player moves the handle, so that drawing doesn't round it.
            return Math.Abs(moved - (float)shade) > 0.0005f ? moved : shade;
        }

        // An arrow each way with a caption between. Returns -1, 0 or 1.
        private static int Stepper(UiContext ui, string id, RectF rect, string caption)
        {
            var row = new Area(rect.Inset(0, 3));
            var step = 0;

            if (ui.Button(id + "/down", row.Left(30), "<"))
                step = -1;
            if (ui.Button(id + "/up", row.Right(30), ">"))
                step = 1;

            ui.Draw.Rect(row.Rest, Theme.Field);
            ui.Label(row.Rest, caption, align: Align.Center);

            return step;
        }

        private void DrawProfession(UiContext ui, RectF area)
        {
            var columns = new Area(area);
            var list = new Area(columns.Left(230, Theme.Gap * 3));
            var templates = creator.Templates;

            ui.Label(list.Top(26, 4), "Start from", color: Theme.DimText);
            for (var i = 0; i < templates.Count; i++)
            {
                var row = list.Top(34);
                if (ui.Row("template/" + i, row, i == creator.ChosenTemplate))
                    creator.ApplyTemplate(i);

                ui.Label(row.Inset(14, 0), templates[i]);
            }

            ui.Paragraph(list.Rest.Inset(0, Theme.Gap), "Choosing one sets the attributes and skills. Both can be changed afterwards.", ui.Fonts.Small, Theme.FaintText);

            var table = new Area(columns.Rest);
            var left = creator.RemainingAttributeCredits;
            var heading = table.Top(26, 4);
            ui.Label(heading, "Attributes", color: Theme.DimText);
            ui.Label(heading, $"{left} of {creator.AttributeCredits} credits left", color: left > 0 ? Theme.Warning : Theme.Good, align: Align.Right);

            foreach (var attribute in CharacterCreator.Attributes)
            {
                var row = new Area(table.Top(38));
                var value = creator.Get(attribute);
                var isLocked = creator.IsLocked(attribute);

                ui.Label(row.Left(130), attribute.ToString());

                if (ui.Button("lock/" + attribute, row.Right(84).Inset(0, 4), isLocked ? "Locked" : "Lock", kind: isLocked ? ButtonKind.Primary : ButtonKind.Normal))
                    creator.SetLocked(attribute, !isLocked);

                row.Right(Theme.Gap);
                ui.Label(row.Right(44), value.ToString(), align: Align.Right);
                row.Right(Theme.Gap);

                if (ui.Button("less/" + attribute, row.Left(30, Theme.Gap).Inset(0, 4), "-"))
                    creator.Set(attribute, value - 1);
                if (ui.Button("more/" + attribute, row.Right(30, Theme.Gap).Inset(0, 4), "+"))
                    creator.Set(attribute, value + 1);

                const float span = CharacterCreator.MaxAttribute - CharacterCreator.MinAttribute;
                var at = (value - CharacterCreator.MinAttribute) / span;
                var moved = ui.Slider("attribute/" + attribute, row.Rest.Inset(6, 6), at);

                if (Math.Abs(moved - at) > 0.0005f)
                    creator.Set(attribute, CharacterCreator.MinAttribute + (int)MathF.Round(moved * span));
            }

            table.Top(Theme.Gap);
            Fact(ui, table.Top(26), "Health", creator.Health.ToString());
            Fact(ui, table.Top(26), "Stamina", creator.Stamina.ToString());
            Fact(ui, table.Top(26), "Mana", creator.Mana.ToString());

            ui.Paragraph(table.Bottom(40), "Raising an attribute past the credits takes from the others. A locked attribute keeps its value.", ui.Fonts.Small, Theme.FaintText);
        }

        private void DrawSkills(UiContext ui, RectF area)
        {
            var rows = new Area(area);
            var heading = rows.Top(26, Theme.Gap);
            var left = creator.RemainingSkillCredits;

            ui.Label(heading, "Skills", color: Theme.DimText);
            ui.Label(heading, $"{left} of {creator.SkillCredits} credits left", color: left > 0 ? Theme.Warning : Theme.Good, align: Align.Right);

            var skills = creator.Skills;
            const float rowHeight = 34;
            var content = ui.BeginScroll("skills", rows.Rest, skills.Count * rowHeight);

            for (var i = 0; i < skills.Count; i++)
            {
                var skill = skills[i];
                var rect = new RectF(content.X, content.Y + i * rowHeight, content.Width, rowHeight);

                // Rows scrolled out of sight are neither drawn nor pressed.
                if (rect.Bottom < rows.Rest.Y || rect.Y > rows.Rest.Bottom)
                    continue;

                if (i % 2 == 1)
                    ui.Draw.Rect(rect, Theme.RowHot.WithAlpha(90));

                var row = new Area(rect.Inset(8, 0));
                var higher = skill.Level + 1;
                var lower = skill.Level - 1;

                if (ui.Button("skill/more/" + skill.Id, row.Right(30).Inset(0, 4), "+", enabled: creator.CanSetSkillLevel(skill.Id, higher)))
                    creator.SetSkillLevel(skill.Id, higher);
                row.Right(4);
                if (ui.Button("skill/less/" + skill.Id, row.Right(30, Theme.Gap * 2).Inset(0, 4), "-", enabled: creator.CanSetSkillLevel(skill.Id, lower)))
                    creator.SetSkillLevel(skill.Id, lower);

                ui.Label(row.Right(200, Theme.Gap), $"train {skill.TrainedCost}, specialize {skill.SpecializedCost}", ui.Fonts.Small, Theme.FaintText, Align.Right);

                var color = skill.Level == SkillAdvancementClass.Specialized ? Theme.Accent : skill.Level == SkillAdvancementClass.Trained ? Theme.Good : Theme.FaintText;
                ui.Label(row.Right(120, Theme.Gap), skill.Level.ToString(), color: color);
                ui.Label(row.Rest, skill.Name);
            }

            ui.EndScroll();
        }

        private void DrawTown(UiContext ui, RectF area)
        {
            var rows = new Area(area);
            ui.Label(rows.Top(26, 4), "Where the character starts", color: Theme.DimText);

            foreach (var town in creator.StartAreas)
            {
                var allowed = hasExpansion || town.Id != ExpansionTown;
                var row = rows.Top(34);

                if (ui.Row("town/" + town.Id, row, town.Id == creator.StartArea, allowed))
                    creator.SetStartArea(town.Id);

                ui.Label(row.Inset(14, 0), town.Name, color: allowed ? Theme.Text : Theme.FaintText);
            }
        }

        private void DrawReview(UiContext ui, RectF area)
        {
            var rows = new Area(area);
            ui.Label(rows.Top(26, 4), "Name", color: Theme.DimText);

            var field = new Area(rows.Top(Theme.ButtonHeight, 4));
            if (ui.TextField(NameField, field.Left(360, Theme.Gap * 2), ref typedName, CharacterName.MaxLength, CharacterName.IsTypeable, "Type a name"))
            {
                creator.SetName(typedName);
                Refusal = null;
            }

            // What will be sent, where it differs from what was typed.
            if (creator.Name.Length > 0 && creator.Name != typedName)
                ui.Label(field.Rest, "Will be created as " + creator.Name, ui.Fonts.Small, Theme.DimText);

            var hint = rows.Top(22, Theme.Gap);
            if (Refusal != null)
                ui.Label(hint, Refusal, ui.Fonts.Small, Theme.Danger);
            else
                ui.Label(hint, "Letters, spaces, apostrophes and hyphens, up to 32 characters.", ui.Fonts.Small, Theme.FaintText);

            var heritage = creator.Heritages.First(choice => choice.Id == creator.Heritage).Name;
            var gender = creator.Genders.First(choice => choice.Id == creator.Gender).Name;
            Fact(ui, rows.Top(26), "Heritage", $"{heritage}, {gender}");

            if (!creator.IsOlthoi)
            {
                Fact(ui, rows.Top(26), "Profession", creator.Templates[creator.FittedTemplate()]);
                Fact(ui, rows.Top(26), "Town", creator.StartAreas.First(town => town.Id == creator.StartArea).Name);
            }

            Fact(ui, rows.Top(26), "Attributes", string.Join("   ", CharacterCreator.Attributes.Select(attribute => $"{attribute} {creator.Get(attribute)}")));

            if (creator.RemainingAttributeCredits > 0)
                Fact(ui, rows.Top(26), "", $"{creator.RemainingAttributeCredits} attribute credits not spent", Theme.Warning);
            if (creator.RemainingSkillCredits > 0)
                Fact(ui, rows.Top(26), "", $"{creator.RemainingSkillCredits} skill credits not spent, which the character keeps", Theme.DimText);

            var skills = creator.Skills;
            rows.Top(Theme.Gap);
            SkillLine(ui, ref rows, "Specialized", skills.Where(skill => skill.Level == SkillAdvancementClass.Specialized));
            SkillLine(ui, ref rows, "Trained", skills.Where(skill => skill.Level == SkillAdvancementClass.Trained));
        }

        private static void SkillLine(UiContext ui, ref Area rows, string title, IEnumerable<CreationSkill> skills)
        {
            var names = string.Join(", ", skills.Select(skill => skill.Name));
            if (names.Length == 0)
                return;

            var columns = new Area(rows.Rest);
            ui.Label(new RectF(columns.Rest.X, columns.Rest.Y, 150, 26), title, color: Theme.DimText);
            columns.Left(150);
            var used = ui.Paragraph(new RectF(columns.Rest.X, columns.Rest.Y + 2, columns.Rest.Width, 0), names);

            rows.Top(Math.Max(26, used + 4), 4);
        }

        private static void Fact(UiContext ui, RectF rect, string title, string value, Color? color = null)
        {
            var row = new Area(rect);
            ui.Label(row.Left(150), title, color: Theme.DimText);
            ui.Label(row.Rest, value, color: color);
        }

        // The dialog that asks before a character is sent with attribute credits left. Returns true to send it.
        private bool DrawCreditWarning(UiContext ui, RectF area)
        {
            ui.Enabled = true;
            ui.Draw.Rect(area, Theme.Shade);

            var dialog = area.Centered(520, 220);
            ui.Panel(dialog);

            var inside = new Area(dialog.Inset(Theme.Padding * 1.5f));
            ui.Label(inside.Top(34, Theme.Gap), "Attribute credits left over", ui.Fonts.Large);
            ui.Paragraph(inside.Rest, $"{creator.RemainingAttributeCredits} attribute credits aren't spent, and they are lost once the character is made.", ui.Fonts.Small, Theme.DimText);

            var row = new Area(inside.Bottom(Theme.ButtonHeight));
            var send = false;

            if (ui.Button("credits/back", row.Right(130, Theme.Gap), "Go back") || ui.Input.Take(UiKey.Escape))
                confirmingCredits = false;

            if (ui.Button("credits/create", row.Right(170), "Create anyway", kind: ButtonKind.Primary))
            {
                confirmingCredits = false;
                send = true;
            }

            return send;
        }
    }
}
