using System;
using System.Collections.Generic;

using ACE.Networking.Common.Messages.GameMessages;
using ACE.Networking.Common.Messages.Structures;
using Mag_ACClient.Core;
using Mag_ACClient.Rendering;
using Mag_ACClient.Ui;

namespace Mag_ACClient.Screens
{
    /// <summary>
    /// The account's characters, and the buttons to make one, delete one or leave.
    /// Deleting asks the player to type the character's name first.
    /// </summary>
    internal sealed class CharacterListScreen
    {
        private const string ConfirmField = "delete/name";

        private bool confirming;
        private string typed = "";

        /// <summary>
        /// The character the cursor is on, or 0.
        /// </summary>
        public uint SelectedId { get; set; }

        /// <summary>
        /// Whether the dialog that confirms a delete is open.
        /// </summary>
        public bool IsConfirming => confirming;

        /// <param name="creationProblem">Why a character can't be made here, or null if one can.</param>
        /// <param name="notice">A line about what last happened, or null.</param>
        public CharacterListAction Draw(UiContext ui, RectF area, GameMessageCharacterList list, string creationProblem, string notice, bool noticeIsError)
        {
            var shown = CharacterChoice.InRetailOrder(list.Characters);
            var selected = Find(shown, SelectedId);

            if (selected == null && shown.Count > 0)
            {
                SelectedId = CharacterChoice.FirstSelected(list.Characters);
                selected = Find(shown, SelectedId);
            }

            var action = CharacterListAction.None;
            ui.Enabled = !confirming;

            if (ui.Enabled)
                MoveWithKeys(ui, shown);

            var column = new Area(area.Centered(Math.Min(area.Width - 2 * Theme.Padding, 880), area.Height - 2 * Theme.Padding));

            var heading = column.Top(44, Theme.Gap);
            ui.Label(heading, "Characters", ui.Fonts.Large);
            // retail: gmCharacterManagementUI::UpdateButtons counts the characters waiting to be deleted too.
            ui.Label(heading, $"{list.Characters.Count} of {list.SlotCount} slots used", ui.Fonts.Small, Theme.DimText, Align.Right);

            var footer = column.Bottom(28, Theme.Gap);
            if (notice != null)
                ui.Label(footer, notice, ui.Fonts.Small, noticeIsError ? Theme.Danger : Theme.Good);

            var buttons = new Area(column.Right(210, Theme.Gap * 2));

            // A character that waits to be deleted can't be played.
            var playable = selected != null && selected.Value.SecondsGreyedOut == 0;
            if (ui.Button("enter", buttons.Top(Theme.ButtonHeight + 6, Theme.Gap * 2), "Enter world", enabled: playable, kind: ButtonKind.Primary)
                || (playable && ui.Enabled && ui.Input.Take(UiKey.Enter)))
            {
                action = CharacterListAction.Enter;
            }

            var full = list.Characters.Count >= list.SlotCount;
            if (ui.Button("create", buttons.Top(Theme.ButtonHeight, 4), "New character", enabled: !full && creationProblem == null))
                action = CharacterListAction.Create;

            var why = full ? "Every slot is taken, the deleted characters' too." : creationProblem;
            if (why != null)
                buttons.Top(ui.Paragraph(buttons.Rest, why, ui.Fonts.Small, Theme.Warning), Theme.Gap * 2);
            else
                buttons.Top(Theme.Gap);

            var deletable = selected != null && selected.Value.SecondsGreyedOut == 0;
            if (ui.Button("delete", buttons.Top(Theme.ButtonHeight, Theme.Gap), "Delete", enabled: deletable, kind: deletable ? ButtonKind.Danger : ButtonKind.Normal))
            {
                confirming = true;
                typed = "";
                ui.Focus(ConfirmField);
            }

            if (ui.Button("quit", buttons.Bottom(Theme.ButtonHeight), "Quit"))
                action = CharacterListAction.Quit;

            var panel = column.Rest;
            ui.Panel(panel);

            const float rowHeight = 38;
            var rows = ui.BeginScroll("characters", panel.Inset(1), shown.Count * rowHeight);

            for (var i = 0; i < shown.Count; i++)
            {
                var character = shown[i];
                var row = new RectF(rows.X, rows.Y + i * rowHeight, rows.Width, rowHeight);
                var waiting = character.SecondsGreyedOut != 0;

                if (ui.Row("character/" + character.Id, row, character.Id == SelectedId))
                    SelectedId = character.Id;

                ui.Label(row.Inset(14, 0), character.Name, color: waiting ? Theme.FaintText : Theme.Text);
                if (waiting)
                    ui.Label(row.Inset(14, 0), "Deleted: its slot is held until the server lets go of it", ui.Fonts.Small, Theme.Danger, Align.Right);
            }

            if (shown.Count == 0)
                ui.Label(panel, "This account has no characters yet", color: Theme.DimText, align: Align.Center);

            ui.EndScroll();

            if (confirming && selected != null && DrawConfirmation(ui, area, selected.Value))
                action = CharacterListAction.Delete;

            ui.Enabled = true;
            return action;
        }

        // The dialog over the list. Returns true when the player has typed the name and said to go ahead.
        private bool DrawConfirmation(UiContext ui, RectF area, CharacterIdentity character)
        {
            ui.Enabled = true;
            ui.Draw.Rect(area, Theme.Shade);

            var dialog = area.Centered(540, 300);
            ui.Panel(dialog);

            var inside = new Area(dialog.Inset(Theme.Padding * 1.5f));
            ui.Label(inside.Top(34, Theme.Gap), $"Delete {character.Name}?", ui.Fonts.Large);

            var text = "The server keeps a deleted character for a while, about an hour on most servers, and its slot stays taken until then. "
                + "To go ahead, type the character's name.";
            var used = ui.Paragraph(inside.Rest, text, ui.Fonts.Small, Theme.DimText);
            inside.Top(used, Theme.Gap * 1.5f);

            // The dialog has the one field, which keeps the keyboard for as long as the dialog is open.
            ui.Focus(ConfirmField);
            ui.TextField(ConfirmField, inside.Top(Theme.ButtonHeight, Theme.Gap * 2), ref typed, 40, placeholder: character.Name);

            var matches = string.Equals(typed.Trim(), character.Name, StringComparison.OrdinalIgnoreCase);
            var row = new Area(inside.Bottom(Theme.ButtonHeight));
            var confirmed = false;

            if (ui.Button("delete/cancel", row.Right(130, Theme.Gap), "Cancel") || ui.Input.Take(UiKey.Escape))
                confirming = false;

            if (ui.Button("delete/confirm", row.Right(170), "Delete character", enabled: matches, kind: matches ? ButtonKind.Danger : ButtonKind.Normal)
                || (matches && ui.Input.Take(UiKey.Enter)))
            {
                confirming = false;
                confirmed = true;
            }

            return confirmed;
        }

        private void MoveWithKeys(UiContext ui, List<CharacterIdentity> shown)
        {
            var step = (ui.Input.Take(UiKey.Down) ? 1 : 0) - (ui.Input.Take(UiKey.Up) ? 1 : 0);
            if (step == 0 || shown.Count == 0)
                return;

            var index = shown.FindIndex(character => character.Id == SelectedId);
            SelectedId = shown[Math.Clamp(index + step, 0, shown.Count - 1)].Id;
        }

        private static CharacterIdentity? Find(List<CharacterIdentity> characters, uint id)
        {
            foreach (var character in characters)
            {
                if (character.Id == id)
                    return character;
            }

            return null;
        }
    }
}
