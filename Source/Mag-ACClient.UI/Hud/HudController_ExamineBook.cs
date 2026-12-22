using System;
using System.Collections.Generic;

using ACE.Entity.Enum;

namespace Mag_ACClient.UI
{
    public sealed partial class HudController
    {
        public void CloseExaminePanel()
        {
            CommitInscriptionIfChanged();
            InscriptionFocused = false;
            ShowExaminePanel = false;
        }

        public void OpenBook(uint bookId, string title, int maxPages, int maxCharsPerPage, uint playerId, IEnumerable<BookPageEntry> pages)
        {
            CommitBookPageIfDirty();
            Book.Clear();
            Book.BookId = bookId;
            Book.Title = title ?? string.Empty;
            Book.MaxPages = maxPages;
            Book.MaxCharactersPerPage = maxCharsPerPage > 0 ? maxCharsPerPage : 1000;
            Book.PlayerId = playerId;
            if (pages != null)
                Book.Pages.AddRange(pages);
            Book.CurrentPageIndex = 0;
            Book.EditText = Book.CurrentPage?.Text ?? string.Empty;
            Book.Dirty = false;
            bookTextScroll = 0;
            ShowPanelsDock = true;
            SelectTab(HudPanelTab.Book);
            if (Book.Pages.Count == 0 && Book.MaxPages > 0)
                BookPageAddRequested?.Invoke(Book.BookId);
            else if (Book.CurrentPage != null && !Book.CurrentPage.Loaded)
                BookPageRequested?.Invoke(Book.BookId, 0);
        }

        public void ApplyBookPageData(uint bookId, int pageIndex, BookPageEntry data)
        {
            if (Book.BookId != bookId || pageIndex < 0)
                return;
            while (Book.Pages.Count <= pageIndex)
                Book.Pages.Add(new BookPageEntry());
            Book.Pages[pageIndex] = data;
            if (Book.CurrentPageIndex == pageIndex)
            {
                Book.EditText = data.Text ?? string.Empty;
                Book.Dirty = false;
                bookTextScroll = 0;
            }
        }

        public void ApplyBookPageAdded(uint bookId, int pageIndex, bool success)
        {
            if (Book.BookId != bookId)
                return;
            if (!success)
            {
                BookDataRequested?.Invoke(bookId);
                return;
            }
            while (Book.Pages.Count <= pageIndex)
                Book.Pages.Add(new BookPageEntry { AuthorId = Book.PlayerId, AuthorName = CharacterName ?? string.Empty, Loaded = true, Text = string.Empty });
            Book.CurrentPageIndex = pageIndex;
            Book.EditText = Book.CurrentPage?.Text ?? string.Empty;
            Book.Dirty = false;
            Book.IsCurrentPageNewlyAddedBlank = string.IsNullOrWhiteSpace(Book.EditText);
            bookTextScroll = 0;
        }

        public void ApplyBookPageDeleted(uint bookId, int pageIndex, bool success)
        {
            if (!success || Book.BookId != bookId || pageIndex < 0 || pageIndex >= Book.Pages.Count)
                return;
            Book.Pages.RemoveAt(pageIndex);
            Book.CurrentPageIndex = Math.Clamp(Book.CurrentPageIndex, 0, Math.Max(0, Book.Pages.Count - 1));
            Book.EditText = Book.CurrentPage?.Text ?? string.Empty;
            Book.Dirty = false;
            bookTextScroll = 0;
            if (Book.CurrentPage != null && !Book.CurrentPage.Loaded)
                BookPageRequested?.Invoke(Book.BookId, Book.CurrentPageIndex);
        }

        public void TurnBookPage(int delta)
        {
            if (!Book.IsOpen || delta == 0)
                return;

            var deletedCurrent = CommitBookPageIfDirty();
            if (deletedCurrent)
            {
                if (delta < 0 && Book.CurrentPageIndex > 0)
                    Book.CurrentPageIndex--;
                return;
            }

            var next = Book.CurrentPageIndex + delta;
            if (next < 0)
                return;

            if (next >= Book.Pages.Count)
            {
                if (delta > 0)
                {
                    if (Book.CanAddPage)
                        BookPageAddRequested?.Invoke(Book.BookId);
                    else if (Book.MaxPages > 0 && Book.Pages.Count < Book.MaxPages
                        && Book.CurrentPage != null
                        && Book.CurrentPage.AuthorId == Book.PlayerId
                        && string.IsNullOrWhiteSpace(Book.EditText))
                    {
                        var title = string.IsNullOrWhiteSpace(Book.Title) ? "book" : Book.Title;
                        AddChatMessage($"The {title} is already open to a blank page", null, (ChatMessageType)ChatManager.TransientNoticeChannel);
                    }
                }
                return;
            }

            Book.CurrentPageIndex = next;
            Book.EditText = Book.CurrentPage?.Text ?? string.Empty;
            Book.Dirty = false;
            bookTextScroll = 0;
            if (Book.CurrentPage != null && !Book.CurrentPage.Loaded)
                BookPageRequested?.Invoke(Book.BookId, next);
        }

        public void JumpToBookPage(int pageIndex)
        {
            if (!Book.IsOpen || pageIndex < 0)
                return;

            var deletedCurrent = CommitBookPageIfDirty();
            if (pageIndex >= Book.Pages.Count)
            {
                if (Book.CanAddPage)
                    BookPageAddRequested?.Invoke(Book.BookId);
                return;
            }
            if (deletedCurrent && pageIndex >= Book.Pages.Count)
                pageIndex = Math.Max(0, Book.Pages.Count - 1);

            Book.CurrentPageIndex = pageIndex;
            Book.EditText = Book.CurrentPage?.Text ?? string.Empty;
            Book.Dirty = false;
            Book.IsCurrentPageNewlyAddedBlank = false;
            bookTextScroll = 0;
            if (Book.CurrentPage != null && !Book.CurrentPage.Loaded)
                BookPageRequested?.Invoke(Book.BookId, pageIndex);
        }

        public void ToggleBookPageDropdown()
        {
            if (bookPageMenuEl == null || !Book.IsOpen)
                return;

            if (activeDropdown != null && ReferenceEquals(activeDropdown.Anchor, bookPageMenuEl))
            {
                CloseDropdown();
                return;
            }

            var maxEntries = Math.Max(Book.Pages.Count, Book.MaxPages);
            var entries = new List<DropdownEntry>(Math.Max(1, maxEntries));
            for (var i = 0; i < maxEntries; i++)
            {
                if (i < Book.Pages.Count)
                {
                    var p = Book.Pages[i];
                    var secondary = !p.IgnoreAuthor && !string.IsNullOrWhiteSpace(p.AuthorName)
                        ? $"- {p.AuthorName}"
                        : p.Loaded && string.IsNullOrWhiteSpace(p.Text) ? "(blank)" : string.Empty;
                    entries.Add(new DropdownEntry($"Page {i + 1}", secondary, i, i == Book.CurrentPageIndex));
                }
                else
                    entries.Add(new DropdownEntry($"Page {i + 1}", "(blank)", i, false));
            }
            if (entries.Count == 0)
                entries.Add(new DropdownEntry("Page 1", "(blank)", 0, true));

            OpenDropdown(new ActiveDropdownState
            {
                Anchor = bookPageMenuEl,
                Entries = entries,
                OnSelected = JumpToBookPage,
                RowHeight = 18,
                MaxVisibleRows = 8,
                RowBgTextureId = 0x06001276u,
                BgColor = new UiColor(204, 184, 140, 250),
                HoverBgColor = new UiColor(172, 146, 98, 250),
                BorderColor = new UiColor(84, 64, 38, 255),
                TextColor = new UiColor(30, 22, 14, 255),
                OutlineColor = null,
                FontId = bookPageNumEl?.FontId is > 0 ? bookPageNumEl.FontId : DefaultFontId
            });
        }

        public bool CommitBookPageIfDirty()
        {
            if (!Book.IsOpen || !Book.CanEditCurrentPage)
                return false;

            var page = Book.CurrentPage;
            var text = Book.EditText ?? string.Empty;
            if (!Book.Dirty)
            {
                // Retail gmBookUI::CloseCurPage deletes untouched newly-added blank pages authored by the player.
                if (Book.IsCurrentPageNewlyAddedBlank && string.IsNullOrWhiteSpace(text) && page.AuthorId == Book.PlayerId)
                {
                    Book.IsCurrentPageNewlyAddedBlank = false;
                    BookPageDeleteRequested?.Invoke(Book.BookId, Book.CurrentPageIndex);
                    return true;
                }
                return false;
            }

            Book.Dirty = false;
            Book.IsCurrentPageNewlyAddedBlank = false;
            page.Text = text;
            if (string.IsNullOrWhiteSpace(text) && page.AuthorId == Book.PlayerId)
            {
                BookPageDeleteRequested?.Invoke(Book.BookId, Book.CurrentPageIndex);
                return true;
            }

            BookPageModifyRequested?.Invoke(Book.BookId, Book.CurrentPageIndex, text);
            return false;
        }

        private void CommitInscriptionIfChanged()
        {
            if (CurrentExamine == null || !CurrentExamine.CanEditInscription || CurrentExamine.ObjectId == 0)
                return;

            var original = CurrentExamine.Inscription ?? string.Empty;
            var edited = inscriptionEditText ?? string.Empty;
            if (string.Equals(original, edited, StringComparison.Ordinal))
                return;
            if (string.IsNullOrEmpty(edited) && string.IsNullOrEmpty(CurrentExamine.ScribeName))
                return;

            CurrentExamine.Inscription = edited;
            CurrentExamine.ScribeName = string.IsNullOrEmpty(edited) ? null : CharacterName;
            InscriptionSubmitted?.Invoke(CurrentExamine.ObjectId, edited);
        }

        private void SyncExamineElements()
        {
            if (examinePanel == null)
                return;

            examinePanel.Visible = ShowExaminePanel && CurrentExamine != null;
            if (CurrentExamine == null)
                return;

            if (!ReferenceEquals(CurrentExamine, lastExamineData))
            {
                if (lastExamineData == null || CurrentExamine.ObjectId != lastExamineData.ObjectId)
                    examineScrollOffset = 0;
                lastExamineData = CurrentExamine;
                inscriptionEditText = CurrentExamine.Inscription ?? string.Empty;
                InscriptionFocused = false;
            }

            if (examineTitleEl != null)
                examineTitleEl.Text = CurrentExamine.DisplayTitle;
            if (examineIconEl != null)
                examineIconEl.ImageTextureId = ResolveIcon(CurrentExamineIcon);

            var kind = CurrentExamine.EffectiveKind;
            if (examineItemPage != null)
                examineItemPage.Visible = kind == AppraisalKind.Item;
            if (examineCreaturePage != null)
                examineCreaturePage.Visible = kind == AppraisalKind.Creature;
            if (examineSpellPage != null)
                examineSpellPage.Visible = kind == AppraisalKind.Spell;

            if (kind == AppraisalKind.Item)
            {
                if (examineInscriptionEl != null)
                {
                    var showBox = CurrentExamine.CanEditInscription || !string.IsNullOrEmpty(CurrentExamine.Inscription);
                    examineInscriptionEl.Visible = showBox;
                    if (showBox)
                    {
                        var isEmptyPlaceholder = !InscriptionFocused && string.IsNullOrEmpty(inscriptionEditText) && CurrentExamine.CanEditInscription;
                        examineInscriptionEl.Text = isEmptyPlaceholder ? "<Inscribe here>" : inscriptionEditText;
                        examineInscriptionEl.CaretVisible = InscriptionFocused;
                        examineInscriptionEl.CaretIndex = inscriptionEditText.Length;
                        var state = isEmptyPlaceholder && examineInscriptionEl.HasState(ExamineInscriptionPlaceholderState)
                            ? ExamineInscriptionPlaceholderState
                            : UiElement.StateNormal;
                        examineInscriptionEl.SetState(state);
                    }
                }
                if (examineSignatureEl != null)
                {
                    var hasScribe = !string.IsNullOrEmpty(CurrentExamine.ScribeName);
                    examineSignatureEl.Visible = hasScribe;
                    examineSignatureEl.Text = hasScribe ? $"--{CurrentExamine.ScribeName}" : string.Empty;
                }
            }
            else if (kind == AppraisalKind.Creature)
            {
                if (examineCreatureLevelEl != null)
                    examineCreatureLevelEl.Text = CurrentExamine.Level.HasValue ? CurrentExamine.Level.Value.ToString() : "???";
                if (examineCreatureSubpanelEl != null)
                    examineCreatureSubpanelEl.Visible = !CurrentExamine.IsPlayer;
                if (examineCreatureSpeciesEl != null)
                    examineCreatureSpeciesEl.Text = CurrentExamine.Species ?? string.Empty;
                if (examineCharSubpanelEl != null)
                    examineCharSubpanelEl.Visible = CurrentExamine.IsPlayer;
                if (examineCharHeritageEl != null)
                    examineCharHeritageEl.Text = CurrentExamine.Heritage ?? string.Empty;
                if (examineCharProfessionEl != null)
                    examineCharProfessionEl.Text = CurrentExamine.Profession ?? string.Empty;
                if (examineCharPkEl != null)
                    examineCharPkEl.Text = CurrentExamine.PkStatusText ?? string.Empty;
                if (examineCharAllegianceEl != null)
                    examineCharAllegianceEl.Text = CurrentExamine.AllegianceName ?? string.Empty;
            }
            else if (kind == AppraisalKind.Spell)
            {
                if (examineSpellSchoolEl != null)
                    examineSpellSchoolEl.Text = !string.IsNullOrEmpty(CurrentExamine.SpellSchoolName) ? $"School: {CurrentExamine.SpellSchoolName}" : string.Empty;
                if (examineSpellIconEl != null)
                    examineSpellIconEl.ImageTextureId = ResolveIcon(CurrentExamineIcon);
                if (examineSpellManaEl != null)
                    examineSpellManaEl.Text = CurrentExamine.SpellManaMod > 0
                        ? $"Mana: {CurrentExamine.SpellManaCost} + {CurrentExamine.SpellManaMod} per target"
                        : $"Mana: {CurrentExamine.SpellManaCost}";
                if (examineSpellDurationEl != null)
                    examineSpellDurationEl.Text = !string.IsNullOrEmpty(CurrentExamine.SpellDurationText) ? $"Duration: {CurrentExamine.SpellDurationText}" : string.Empty;
                if (examineSpellRangeEl != null)
                    examineSpellRangeEl.Text = !string.IsNullOrEmpty(CurrentExamine.SpellRangeText) ? $"Range: {CurrentExamine.SpellRangeText}" : string.Empty;
            }
        }

        private void SyncBookElements()
        {
            if (bookTitleEl != null)
                bookTitleEl.Text = Book.Title;
            if (bookPageNumEl != null)
                bookPageNumEl.Text = Book.Pages.Count > 0 ? $"Page {Book.CurrentPageIndex + 1}" : "Page 1";
            if (bookAuthorEl != null)
            {
                var page = Book.CurrentPage;
                bookAuthorEl.Text = page != null && !page.IgnoreAuthor && !string.IsNullOrWhiteSpace(page.AuthorName)
                    ? $"- {page.AuthorName}"
                    : string.Empty;
            }
            if (bookPrevBtn != null && !ReferenceEquals(pressedElement, bookPrevBtn))
            {
                var state = Book.IsOpen && Book.CurrentPageIndex > 0 ? UiElement.StateNormal : UiElement.StateDisabled;
                if (bookPrevBtn.HasState(state))
                    bookPrevBtn.SetState(state);
            }
            if (bookNextBtn != null && !ReferenceEquals(pressedElement, bookNextBtn))
            {
                var canAdvance = Book.IsOpen && (Book.CurrentPageIndex + 1 < Book.Pages.Count || Book.CanAddPage
                    || (Book.MaxPages > 0 && Book.Pages.Count < Book.MaxPages && Book.CurrentPage != null && Book.CurrentPage.AuthorId == Book.PlayerId));
                var state = canAdvance ? UiElement.StateNormal : UiElement.StateDisabled;
                if (bookNextBtn.HasState(state))
                    bookNextBtn.SetState(state);
            }
            if (activeDropdown != null && ReferenceEquals(activeDropdown.Anchor, bookPageMenuEl) && (!Book.IsOpen || !ShowPanelsDock || ActiveTab != HudPanelTab.Book))
                CloseDropdown();
        }

        private void DrawBookBody(UiElement el, UiDrawList list, UiRect clip)
        {
            var font = currentFontResolver?.Invoke(el.FontId != 0 ? el.FontId : DefaultFontId);
            if (font == null || !Book.IsOpen)
                return;

            var page = Book.CurrentPage;
            var text = page == null
                ? string.Empty
                : !page.Loaded
                    ? "Loading page..."
                    : (Book.EditText ?? string.Empty);

            var lineH = Math.Max(12, font.LineHeight);
            var maxW = Math.Max(0, el.Bounds.Width - 10);
            var y = el.Bounds.Y + 4 - bookTextScroll * lineH;
            var lines = text.Split('\n');
            var textColor = new UiColor(30, 22, 14, 255);
            for (var i = 0; i < lines.Length; i++)
            {
                var (w, measuredH) = font.Measure(lines[i], maxW);
                var h = Math.Max(lineH, measuredH);
                if (y + h >= el.Bounds.Y && y < el.Bounds.Bottom)
                {
                    font.EmitText(list, lines[i], el.Bounds.X + 5, y, maxW, textColor, null, clip);
                    if (BookEditFocused && i == lines.Length - 1)
                        list.AddSolid(new UiRect(el.Bounds.X + 5 + Math.Min(maxW, w), y, 1, font.LineHeight), textColor, clip);
                }
                y += h;
            }
        }

        private void DrawExamineBody(UiElement el, UiDrawList list, UiRect clip)
        {
            if (CurrentExamine == null)
                return;

            var font = currentFontResolver?.Invoke(el.FontId != 0 ? el.FontId : DefaultFontId);
            if (font == null)
                return;

            var lineH = Math.Max(12, font.LineHeight);
            var y = el.Bounds.Y + 4 - examineScrollOffset * lineH;
            var maxW = Math.Max(0, el.Bounds.Width - 8);
            if (examineTitleEl == null && !string.IsNullOrEmpty(CurrentExamine.DisplayTitle))
            {
                var h = Math.Max(lineH, font.Measure(CurrentExamine.DisplayTitle, maxW).Height);
                if (y + h >= el.Bounds.Y && y < el.Bounds.Bottom)
                    font.EmitText(list, CurrentExamine.DisplayTitle, el.Bounds.X + 4, y, maxW, new UiColor(245, 225, 130, 255), null, clip);
                y += h + 2;
            }

            foreach (var line in ItemAppraisalFormatter.Format(CurrentExamine))
            {
                var h = Math.Max(lineH, font.Measure(line.Text, maxW).Height);
                if (y >= el.Bounds.Bottom)
                    break;
                if (y + h >= el.Bounds.Y)
                    font.EmitText(list, line.Text, el.Bounds.X + 4, y, maxW, ItemAppraisalFormatter.ToneColor(line.Tone), null, clip);
                y += h;
            }
        }

        private void DrawExamineCreatureStats(UiElement el, UiDrawList list, UiRect clip)
        {
            if (CurrentExamine == null)
                return;

            var font = currentFontResolver?.Invoke(DefaultFontId);
            if (font == null)
                return;

            var rowH = Math.Max(15, font.LineHeight + 2);
            var y = el.Bounds.Y + 2;
            var maxW = Math.Max(0, el.Bounds.Width - 8);
            foreach (var stat in CurrentExamine.CreatureStats)
            {
                if (y + rowH > el.Bounds.Bottom)
                    break;
                var valW = Math.Max(42, font.Measure(stat.Value, maxW, oneLine: true).Width + 4);
                font.EmitText(list, stat.Label, el.Bounds.X + 4, y, Math.Max(16, maxW - valW), UiColor.White, UiColor.Black, clip, oneLine: true);
                font.EmitText(list, stat.Value, el.Bounds.Right - valW - 2, y, valW, ItemAppraisalFormatter.ToneColor(stat.Tone), UiColor.Black, clip, horizontalJustification: 3u, oneLine: true);
                y += rowH;
            }
        }

        private void DrawExamineCreatureExtra(UiElement el, UiDrawList list, UiRect clip)
        {
            if (CurrentExamine == null)
                return;

            var font = currentFontResolver?.Invoke(DefaultFontId);
            if (font == null)
                return;

            var lineH = Math.Max(13, font.LineHeight);
            var y = el.Bounds.Y + 2 - examineScrollOffset * lineH;
            var maxW = Math.Max(0, el.Bounds.Width - 8);
            foreach (var line in CurrentExamine.CreatureExtraLines)
            {
                var h = Math.Max(lineH, font.Measure(line.Text, maxW).Height);
                if (y >= el.Bounds.Bottom)
                    break;
                if (y + h >= el.Bounds.Y)
                {
                    var color = ItemAppraisalFormatter.ToneColor(line.Tone);
                    var alIdx = line.Text.IndexOf("  AL:", StringComparison.Ordinal);
                    if (alIdx > 0)
                    {
                        var leftText = line.Text.Substring(0, alIdx);
                        var rightText = line.Text.Substring(alIdx + 2);
                        var rightW = Math.Max(42, font.Measure(rightText, maxW, oneLine: true).Width + 4);
                        font.EmitText(list, leftText, el.Bounds.X + 4, y, Math.Max(16, maxW - rightW), color, UiColor.Black, clip, oneLine: true);
                        font.EmitText(list, rightText, el.Bounds.Right - rightW - 2, y, rightW, color, UiColor.Black, clip, horizontalJustification: 3u, oneLine: true);
                    }
                    else
                        font.EmitText(list, line.Text, el.Bounds.X + 4, y, maxW, color, UiColor.Black, clip);
                }
                y += h;
            }
        }

        private void DrawExamineSpellText(UiElement el, UiDrawList list, UiRect clip)
        {
            if (CurrentExamine == null)
                return;

            var font = currentFontResolver?.Invoke(el.FontId != 0 ? el.FontId : DefaultFontId);
            if (font == null)
                return;

            var lineH = Math.Max(12, font.LineHeight);
            var maxW = Math.Max(0, el.Bounds.Width - 8);
            var y = el.Bounds.Y + 4 - examineScrollOffset * lineH;
            var text = string.IsNullOrEmpty(CurrentExamine.SpellWords)
                ? (CurrentExamine.Description ?? string.Empty)
                : $"{CurrentExamine.Description}\n\nWords: {CurrentExamine.SpellWords}";
            if (CurrentExamine.SpellComponents.Count > 0)
                text += "\n\nCOMPONENTS:";

            foreach (var part in text.Split('\n'))
            {
                var h = Math.Max(lineH, font.Measure(part, maxW).Height);
                if (y >= el.Bounds.Bottom)
                    break;
                if (y + h >= el.Bounds.Y)
                    font.EmitText(list, part, el.Bounds.X + 4, y, maxW, UiColor.White, UiColor.Black, clip);
                y += h;
            }
        }

        private void DrawExamineSpellFormula(UiElement el, UiDrawList list, UiRect clip)
        {
            if (CurrentExamine == null || CurrentExamine.SpellComponents.Count == 0)
                return;

            var font = currentFontResolver?.Invoke(DefaultFontId);
            const int RowH = 22;
            var y = el.Bounds.Y + 2;
            foreach (var comp in CurrentExamine.SpellComponents)
            {
                if (y + RowH > el.Bounds.Bottom)
                    break;
                if (comp.IconId != 0)
                    list.AddImage(comp.IconId, new UiRect(el.Bounds.X + 2, y + 1, 20, 20), new System.Numerics.Vector4(0f, 0f, 1f, 1f), comp.Missing ? new UiColor(255, 130, 130, 255) : UiColor.White, clip);
                font?.EmitText(list, comp.Name, el.Bounds.X + 26, y + 3, Math.Max(0, el.Bounds.Width - 30), comp.Missing ? new UiColor(255, 110, 110, 255) : UiColor.White, UiColor.Black, clip, oneLine: true);
                y += RowH;
            }
        }
    }
}
