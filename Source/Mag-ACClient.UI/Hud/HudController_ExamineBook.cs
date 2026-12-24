using System;
using System.Collections.Generic;
using System.Linq;

using ACE.Entity.Enum;
using Mag_ACClient.Assets;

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

        // retail: gmBookUI::OpenBook, the same book again stays on its page
        public void OpenBook(uint bookId, string title, int maxPages, int maxCharsPerPage, uint playerId, IEnumerable<BookPageEntry> pages, string objectName = null)
        {
            var previous = Book.BookId == bookId ? Book.CurrentPageIndex : 0;
            CloseBook();
            Book.BookId = bookId;
            Book.Title = title ?? string.Empty;
            Book.ObjectName = objectName ?? Book.Title;
            Book.MaxPages = maxPages;
            Book.MaxCharactersPerPage = maxCharsPerPage > 0 ? maxCharsPerPage : 1000;
            Book.PlayerId = playerId;
            if (pages != null)
                Book.Pages.AddRange(pages);
            SelectTab(HudPanelTab.Book);
            ShowPanelsDock = true;
            SetBookPage(Math.Clamp(previous, 0, Math.Max(0, Book.Pages.Count - 1)));
        }

        public void ApplyBookPageData(uint bookId, int pageIndex, BookPageEntry data)
        {
            if (Book.BookId != bookId || pageIndex < 0)
                return;
            while (Book.Pages.Count <= pageIndex)
                Book.Pages.Add(new BookPageEntry());
            Book.Pages[pageIndex] = data;
            if (Book.CurrentPageIndex == pageIndex)
                ShowBookPage();
            Book.RequestPending = false;
        }

        // retail: gmBookUI::BookAddPageResponseEvent
        public void ApplyBookPageAdded(uint bookId, int pageIndex, bool success)
        {
            if (Book.BookId != bookId)
                return;
            if (!success || pageIndex != Book.CurrentPageIndex)
            {
                Book.CurrentPageIndex = success ? pageIndex : Book.CurrentPageIndex;
                BookDataRequested?.Invoke(bookId);
                return;
            }
            Book.Pages.Insert(Math.Min(pageIndex, Book.Pages.Count),
                new BookPageEntry { AuthorId = Book.PlayerId, AuthorName = CharacterName ?? string.Empty, Loaded = true, Text = string.Empty });
            ShowBookPage();
            Book.RequestPending = false;
        }

        public void ApplyBookPageDeleted(uint bookId, bool success)
        {
            // The page left the list when the delete was sent.
            if (success || Book.BookId != bookId)
                return;

            // the page numbers here are one off the server's, so nothing is written back before the book is read again
            Book.RequestPending = true;
            BookDataRequested?.Invoke(bookId);
        }

        public void TurnBookPage(int delta) => SetBookPage(Book.CurrentPageIndex + delta);

        // retail: gmBookUI::SetCurPage
        public void SetBookPage(int pageIndex)
        {
            if (!Book.IsOpen || Book.RequestPending || pageIndex < 0 || pageIndex >= Book.MaxPages || pageIndex == Book.CurrentPageIndex)
                return;

            var leavingBlankEnd = Book.CurrentPageIndex == Book.Pages.Count - 1 && pageIndex > Book.CurrentPageIndex && Book.IsOwnBlankPage;
            if (pageIndex > Book.Pages.Count || leavingBlankEnd)
            {
                AddChatMessage($"The {Book.ObjectName} is already open to a blank page", null, (ChatMessageType)ChatManager.TransientNoticeChannel);
                return;
            }

            if (CloseBookPage() && pageIndex > Book.CurrentPageIndex)
                pageIndex--;
            Book.CurrentPageIndex = pageIndex;
            ShowBookPage();

            if (Book.CurrentPage == null)
            {
                Book.RequestPending = true;
                BookPageAddRequested?.Invoke(Book.BookId);
            }
            else if (!Book.CurrentPage.Loaded)
            {
                Book.RequestPending = true;
                BookPageRequested?.Invoke(Book.BookId, pageIndex);
            }
        }

        private void ShowBookPage()
        {
            // cut here too, so that closing the page writes it back as retail does
            Book.EditText = CutToLimit(bookTextEl, Book.CurrentPage?.Text ?? string.Empty);
            if (focusedField == HudTextField.Book)
                BlurTextInputs();
            ScrollBookToTop();
        }

        public void CloseBook()
        {
            CloseBookPage();
            Book.Clear();
        }

        // retail: gmBookUI::CloseCurPage, an own page is always sent back, or deleted when blank; true when it was deleted
        public bool CloseBookPage()
        {
            if (!Book.IsOpen || Book.RequestPending || !Book.CanEditCurrentPage)
                return false;

            var page = Book.CurrentPage;
            if (Book.IsOwnBlankPage)
            {
                BookPageDeleteRequested?.Invoke(Book.BookId, Book.CurrentPageIndex);
                Book.Pages.RemoveAt(Book.CurrentPageIndex);
                return true;
            }

            page.Text = Book.EditText;
            BookPageModifyRequested?.Invoke(Book.BookId, Book.CurrentPageIndex, page.Text);
            return false;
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
                    var secondary = !string.IsNullOrWhiteSpace(p.AuthorName) ? $"- {p.AuthorName}" : string.Empty;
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
                OnSelected = SetBookPage
            });
        }

        // retail: ItemExamineUI::HandleInscriptionMousePresses
        private void ExplainLockedInscription()
        {
            var scribe = CurrentExamine.ScribeName;
            var message = !string.IsNullOrEmpty(scribe) && !string.Equals(scribe, CharacterName, StringComparison.OrdinalIgnoreCase)
                ? $"Only {scribe} can change the inscription"
                : CurrentExamine.IsInscribable ? "Item must be in your inventory to inscribe."
                : "This item is not inscribable.";
            AddChatMessage(message, null, (ChatMessageType)ChatManager.TransientNoticeChannel);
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
                    examineScroll.Offset = 0;
                lastExamineData = CurrentExamine;
                inscriptionEditText = CurrentExamine.Inscription ?? string.Empty;
                InscriptionFocused = false;
                BuildSpellFormula();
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
                // retail: ItemExamineUI::SetInscription; what can't be inscribed has an empty box, which a click explains.
                var inscribable = CurrentExamine.IsInscribable;
                if (examineInscriptionEl != null)
                {
                    examineInscriptionEl.Visible = true;
                    var isEmptyPlaceholder = inscribable && !InscriptionFocused && string.IsNullOrEmpty(inscriptionEditText);
                    SyncTextField(HudTextField.Inscription, isEmptyPlaceholder ? "<Inscribe here>" : inscribable ? inscriptionEditText : string.Empty);
                    var state = isEmptyPlaceholder && examineInscriptionEl.HasState(ExamineInscriptionPlaceholderState)
                        ? ExamineInscriptionPlaceholderState
                        : UiElement.StateNormal;
                    if (examineInscriptionEl.StateId != UiElement.StateFocused)
                        examineInscriptionEl.SetState(state);
                    examineInscriptionScrollEl?.SyncScrollbar(examineInscriptionEl.TextScroll);
                }
                if (examineSignatureEl != null)
                {
                    // retail: ItemExamineUI::HandleInscriptionGainingFocus signs at once.
                    var scribe = InscriptionFocused ? CharacterName
                        : inscribable && !string.IsNullOrEmpty(CurrentExamine.Inscription) ? CurrentExamine.ScribeName
                        : null;
                    examineSignatureEl.Visible = !string.IsNullOrEmpty(scribe);
                    examineSignatureEl.Text = examineSignatureEl.Visible ? $"--{scribe}" : string.Empty;
                }
            }
            else if (kind == AppraisalKind.Creature)
            {
                if (examineCreatureLevelEl != null)
                    examineCreatureLevelEl.Text = CurrentExamine.Level.HasValue ? CurrentExamine.Level.Value.ToString() : "???";
                if (examineCreatureSubpanelEl != null)
                    examineCreatureSubpanelEl.Visible = !CurrentExamine.IsCharacterPage;
                if (examineCreatureSpeciesEl != null)
                    examineCreatureSpeciesEl.Text = CurrentExamine.Species ?? string.Empty;
                if (examineCharSubpanelEl != null)
                    examineCharSubpanelEl.Visible = CurrentExamine.IsCharacterPage;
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
                GhostMissingComponents();
            }
        }

        private void SyncBookElements()
        {
            if (bookTitleEl != null)
                bookTitleEl.Text = Book.Title;
            SyncTextField(HudTextField.Book, Book.CurrentPage == null ? string.Empty : Book.CurrentPage.Loaded ? Book.EditText : string.Empty);
            if (bookTextEl != null)
                bookScrollEl?.SyncScrollbar(bookTextEl.TextScroll);
            if (bookPageNumEl != null)
                bookPageNumEl.Text = Book.Pages.Count > 0 ? $"Page {Book.CurrentPageIndex + 1}" : "Page 1";
            if (bookAuthorEl != null)
            {
                var page = Book.CurrentPage;
                bookAuthorEl.Text = page != null && !string.IsNullOrWhiteSpace(page.AuthorName)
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
                var canAdvance = Book.IsOpen && Book.CurrentPageIndex < Book.MaxPages - 1;
                var state = canAdvance ? UiElement.StateNormal : UiElement.StateDisabled;
                if (bookNextBtn.HasState(state))
                    bookNextBtn.SetState(state);
            }
            if (activeDropdown != null && ReferenceEquals(activeDropdown.Anchor, bookPageMenuEl) && (!Book.IsOpen || !ShowPanelsDock || ActiveTab != HudPanelTab.Book))
                CloseDropdown();
        }

        private void ScrollBookToTop()
        {
            if (bookTextEl != null)
                bookTextEl.TextScroll.Offset = 0;
        }

        private void DrawExamineBody(UiElement el, UiDrawList list, UiRect clip)
        {
            if (CurrentExamine == null)
                return;

            var font = currentFontResolver?.Invoke(el.FontId != 0 ? el.FontId : DefaultFontId);
            if (font == null)
                return;

            var lineH = Math.Max(12, font.LineHeight);
            var y = el.Bounds.Y + 4 - examineScroll.Offset;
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
                if (y + h >= el.Bounds.Y && y < el.Bounds.Bottom)
                    font.EmitText(list, line.Text, el.Bounds.X + 4, y, maxW, ItemAppraisalFormatter.ToneColor(line.Tone), null, clip);
                y += h;
            }
            SyncScroll(examineScroll, examineBodyScrollEl, y - el.Bounds.Y + examineScroll.Offset, lineH, el.Bounds.Height);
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
            var y = el.Bounds.Y + 2 - examineScroll.Offset;
            var maxW = Math.Max(0, el.Bounds.Width - 8);
            foreach (var row in CurrentExamine.CreatureRows)
            {
                var valueWidth = row.Value.Length == 0 ? 0 : font.Measure(row.Value, maxW, oneLine: true).Width + 4;
                if (y + lineH >= el.Bounds.Y && y < el.Bounds.Bottom)
                {
                    var color = ItemAppraisalFormatter.ToneColor(row.Tone);
                    font.EmitText(list, row.Label, el.Bounds.X + 4, y, Math.Max(16, maxW - valueWidth), color, UiColor.Black, clip, oneLine: true);
                    if (valueWidth > 0)
                        font.EmitText(list, row.Value, el.Bounds.Right - valueWidth - 2, y, valueWidth, color, UiColor.Black, clip, horizontalJustification: 3u, oneLine: true);
                }
                y += lineH;
            }
            examineScroll.Measure(y - el.Bounds.Y + examineScroll.Offset, lineH, el.Bounds.Height);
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
            var y = el.Bounds.Y + 4 - examineScroll.Offset;
            var text = CurrentExamine.Description ?? string.Empty;
            if (CurrentExamine.SpellComponents.Count > 0)
                text += "\n\nCOMPONENTS:\n" + string.Join("\n", CurrentExamine.SpellComponents.Select(c => "     " + c.Name));

            foreach (var part in text.Split('\n'))
            {
                var h = Math.Max(lineH, font.Measure(part, maxW).Height);
                if (y + h >= el.Bounds.Y && y < el.Bounds.Bottom)
                    font.EmitText(list, part, el.Bounds.X + 4, y, maxW, UiColor.White, UiColor.Black, clip);
                y += h;
            }
            SyncScroll(examineScroll, examineSpellScrollEl, y - el.Bounds.Y + examineScroll.Offset, lineH, el.Bounds.Height);
        }

        // retail: SpellExamineUI::ExamineSpell, a row of component icons centred on where the dat puts the one-icon list.
        private void BuildSpellFormula()
        {
            if (examineSpellFormulaEl == null)
                return;

            examineSpellFormulaEl.Children.Clear();

            foreach (var component in CurrentExamine.SpellComponents)
            {
                var (layoutId, rowId) = examineSpellFormulaEl.RowTemplate(0);
                var icon = UiElement.FromLayoutChild(layoutId, rowId);
                if (icon == null)
                    return;

                icon.ImageTextureId = ResolveIcon(new ItemIconSpec(component.IconId, IsSpellComponent: true));
                icon.AuthoredX = examineSpellFormulaEl.Children.Count * icon.AuthoredWidth;
                icon.AuthoredY = 0;
                icon.MouseVisible = true;
                var weenieClassId = component.WeenieClassId;
                icon.Clicked = _ =>
                {
                    var owned = spellComponents.FirstOrDefault(c => c.WeenieClassId == weenieClassId);
                    if (owned != null && owned.SampleObjectId != 0)
                        SpellComponentIconClicked?.Invoke(owned.SampleObjectId);
                };
                examineSpellFormulaEl.AddChild(icon);
            }

            var count = CurrentExamine.SpellComponents.Count;
            examineSpellFormulaEl.AuthoredX = spellFormulaListX - (count - 1) * (spellFormulaIconWidth / 2);
            examineSpellFormulaEl.AuthoredWidth = count * spellFormulaIconWidth;
        }

        // retail: SpellExamineUI::UpdateComponents, which follows what is in the pack.
        private void GhostMissingComponents()
        {
            if (examineSpellFormulaEl == null)
                return;

            for (var i = 0; i < examineSpellFormulaEl.Children.Count; i++)
            {
                var ghost = examineSpellFormulaEl.Children[i].FindById(ExamineSpellComponentGhostId);
                if (ghost != null)
                {
                    var weenieClassId = CurrentExamine.SpellComponents[i].WeenieClassId;
                    ghost.Visible = !spellComponents.Any(c => c.WeenieClassId == weenieClassId && c.OwnedCount > 0);
                }
            }
        }

        public const uint ExamineCreatureViewportElementId = 0x10000148u;

        // Retail Examine (0x2100006B), Book (0x10000182), Vendor (0x10000062), and SecureTrade (0x1000005F / 0x2100000D) ElementIds.
        private const uint ExamineRootId = 0x100005F2u;

        private const uint ExamineTitleId = 0x1000012Du;
        private const uint ExamineCloseBtnId = 0x100005F3u;
        private const uint ExamineItemPageId = 0x1000012Eu;
        private const uint ExamineCreaturePageId = 0x10000140u;
        private const uint ExamineSpellPageId = 0x10000153u;
        private const uint ExamineIconId = 0x1000013Au;
        private const uint ExamineBodyTextId = 0x1000013Cu;
        private const uint ExamineBodyScrollId = 0x1000013Du;
        private const uint ExamineInscriptionScrollId = 0x1000046Eu;
        private const uint ExamineSpellScrollId = 0x10000164u;
        private const uint ExamineInscriptionBoxId = 0x1000013Eu;
        private const uint ExamineSignatureId = 0x1000013Fu;
        private const uint ExamineInscriptionPlaceholderState = 0x10000050u;
        private const uint ExamineCreatureStatsListId = 0x10000149u;
        private const uint ExamineCreatureLevelId = 0x1000014Cu;
        private const uint ExamineCreatureSubpanelId = 0x1000014Du;
        private const uint ExamineCreatureSpeciesId = 0x1000014Eu;
        private const uint ExamineCharSubpanelId = 0x1000014Fu;
        private const uint ExamineCharHeritageId = 0x10000150u;
        private const uint ExamineCharProfessionId = 0x10000151u;
        private const uint ExamineCharPkId = 0x10000152u;
        private const uint ExamineCharAllegianceId = 0x1000053Au;
        private const uint ExamineCreatureExtraListId = 0x10000335u;
        private const uint ExamineSpellSchoolId = 0x1000015Eu;
        private const uint ExamineSpellIconId = 0x1000015Fu;
        private const uint ExamineSpellManaId = 0x10000160u;
        private const uint ExamineSpellDurationId = 0x10000161u;
        private const uint ExamineSpellRangeId = 0x10000162u;
        private const uint ExamineSpellTextId = 0x10000163u;
        private const uint ExamineSpellFormulaListId = 0x1000032Du;
        private const uint ExamineScrollGutterId = 0x100005F8u;

        private const uint BookTitleId = 0x1000010Fu;
        private const uint BookTextId = 0x10000111u;
        private const uint BookScrollId = 0x1000048Au;
        private const uint BookPrevBtnId = 0x10000114u;
        private const uint BookNextBtnId = 0x10000115u;
        private const uint BookPageMenuId = 0x10000470u;
        private const uint BookAuthorId = 0x10000473u;
        private const uint BookPageNumberId = 0x1000047Bu;

        private bool draggingExaminePortrait;

        private UiElement bookTitleEl;
        private UiElement bookTextEl;
        private UiElement bookPrevBtn;
        private UiElement bookNextBtn;
        private UiElement bookPageMenuEl;
        private UiElement bookPageNumEl;
        private UiElement bookAuthorEl;

        private UiElement examinePanel;
        private UiElement examineTitleEl;
        private UiElement examineItemPage;
        private UiElement examineCreaturePage;
        private UiElement examineSpellPage;
        private UiElement examineIconEl;
        private UiElement examineBodyEl;
        private UiElement examineInscriptionEl;
        private UiElement examineSignatureEl;
        private UiElement examineCreatureLevelEl;
        private UiElement examineCreatureViewportEl;
        private UiElement examineCreatureStatsEl;
        private UiElement examineCreatureExtraEl;
        private UiElement examineCreatureSubpanelEl;
        private UiElement examineCreatureSpeciesEl;
        private UiElement examineCharSubpanelEl;
        private UiElement examineCharHeritageEl;
        private UiElement examineCharProfessionEl;
        private UiElement examineCharPkEl;
        private UiElement examineCharAllegianceEl;
        private UiElement examineSpellSchoolEl;
        private UiElement examineSpellIconEl;
        private UiElement examineSpellManaEl;
        private UiElement examineSpellDurationEl;
        private UiElement examineSpellRangeEl;
        private UiElement examineSpellTextEl;
        private UiElement examineSpellFormulaEl;
        private int spellFormulaListX;
        private int spellFormulaIconWidth;
        private readonly ScrollState examineScroll = new ScrollState(isText: true);
        private UiElement examineBodyScrollEl;
        private UiElement examineInscriptionScrollEl;
        private UiElement examineSpellScrollEl;
        private UiElement bookScrollEl;
        private AppraisalData lastExamineData;
        private string inscriptionEditText = string.Empty;

        public bool ShowExaminePanel { get; set; }

        public AppraisalData CurrentExamine { get; set; }
        public ItemIconSpec CurrentExamineIcon { get; set; }

        public BookState Book { get; } = new BookState();

        public Action<uint> ActionTargetExamineSelected { get; set; }
        public Action<uint, string> InscriptionSubmitted { get; set; }
        public Action<uint> BookDataRequested { get; set; }
        public Action<uint, int> BookPageRequested { get; set; }
        public Action<uint> BookPageAddRequested { get; set; }
        public Action<uint, int> BookPageDeleteRequested { get; set; }
        public Action<uint, int, string> BookPageModifyRequested { get; set; }

        public bool IsExamineCreatureViewportActive => ShowExaminePanel && CurrentExamine != null && CurrentExamine.EffectiveKind == AppraisalKind.Creature && examineCreatureViewportEl != null && examineCreatureViewportEl.Visible && examineCreatureViewportEl.Bounds.Width > 0;
        public UiRect ExamineCreatureViewportRect => IsExamineCreatureViewportActive ? examineCreatureViewportEl.Bounds : default;
        public float ExamineCurrentHeading { get; set; } = PaperdollHeadingDegrees;

        private void BindBookPanelElements(UiElement bookPage)
        {
            bookTitleEl = bookPage.FindById(BookTitleId);
            bookTextEl = bookPage.FindById(BookTextId);
            bookPrevBtn = bookPage.FindById(BookPrevBtnId);
            bookNextBtn = bookPage.FindById(BookNextBtnId);
            bookPageMenuEl = bookPage.FindById(BookPageMenuId);
            bookPageNumEl = bookPageMenuEl?.FindById(BookPageNumberId) ?? bookPage.FindById(BookPageNumberId);
            bookAuthorEl = bookPageMenuEl?.FindById(BookAuthorId) ?? bookPage.FindById(BookAuthorId);
            if (bookPageMenuEl != null)
                bookPageMenuEl.Clicked = _ => ToggleBookPageDropdown();
            if (bookTextEl != null)
            {
                bookTextEl.ClipChildren = true;
                bookScrollEl = bookPage.FindById(BookScrollId);
                BindScroll(bookTextEl, bookScrollEl, bookTextEl.TextScroll);
            }
            if (bookPrevBtn != null)
                bookPrevBtn.Clicked = _ => TurnBookPage(-1);
            if (bookNextBtn != null)
                bookNextBtn.Clicked = _ => TurnBookPage(1);
        }

        private void MountExaminePanel()
        {
            // Floaty Examine panel 0x2100006B (root 0x100005F2, retail 310x400 with 8-piece borders, title bar, close button, and 3 examine pages).
            var examine = UiElement.FromLayoutElement(LayoutExamine, ExamineRootId);
            if (examine != null)
            {
                examinePanel = examine;
                // Where the main HUD's layout 0x21000005 puts it, left of the dock.
                examine.AuthoredX = 180;
                examine.AuthoredY = 128;
                examine.LeftEdge = 2;
                examine.TopEdge = 2;
                examine.RightEdge = 1;
                examine.BottomEdge = 1;
                examine.ZLevel = 6;
                examine.Draggable = true;
                examine.Visible = ShowExaminePanel;
                examine.ApplyFloatyLockState(LockUi);

                examineItemPage = examine.FindById(ExamineItemPageId);
                examineCreaturePage = examine.FindById(ExamineCreaturePageId);
                examineSpellPage = examine.FindById(ExamineSpellPageId);
                if (examineCreaturePage != null)
                    examineCreaturePage.Visible = false;
                if (examineSpellPage != null)
                    examineSpellPage.Visible = false;
                // 0x100005F8 overlays the same semi-transparent scrim (0x06004CC2) over 0x1000012E via retail Blit_Normal copy; hide to avoid double-blending in alpha pass.
                HideById(examine, ExamineScrollGutterId);

                examineTitleEl = examine.FindById(ExamineTitleId);
                var examineCloseBtn = examine.FindById(ExamineCloseBtnId);
                if (examineCloseBtn != null)
                    examineCloseBtn.Clicked = _ => CloseExaminePanel();
                examineIconEl = examine.FindById(ExamineIconId);
                examineBodyEl = examine.FindById(ExamineBodyTextId);
                if (examineBodyEl != null)
                {
                    examineBodyEl.ClipChildren = true;
                    examineBodyEl.PostCustomDraw = DrawExamineBody;
                    examineBodyScrollEl = examine.FindById(ExamineBodyScrollId);
                    BindScroll(examineBodyEl, examineBodyScrollEl, examineScroll);
                }
                examineInscriptionEl = examine.FindById(ExamineInscriptionBoxId);
                examineInscriptionScrollEl = examine.FindById(ExamineInscriptionScrollId);
                BindScroll(examineInscriptionEl, examineInscriptionScrollEl, examineInscriptionEl?.TextScroll);
                examineSignatureEl = examine.FindById(ExamineSignatureId);

                if (examineCreaturePage != null)
                {
                    examineCreatureLevelEl = examineCreaturePage.FindById(ExamineCreatureLevelId);
                    examineCreatureViewportEl = examine.FindById(ExamineCreatureViewportElementId);
                    if (examineCreatureViewportEl != null)
                        examineCreatureViewportEl.CustomDraw = (el, list, clip) => list.AddViewport(ExamineCreatureViewportElementId, el.Bounds, clip);
                    examineCreatureStatsEl = examineCreaturePage.FindById(ExamineCreatureStatsListId);
                    if (examineCreatureStatsEl != null)
                    {
                        examineCreatureStatsEl.ClipChildren = true;
                        examineCreatureStatsEl.CustomDraw = DrawExamineCreatureStats;
                    }
                    examineCreatureExtraEl = examineCreaturePage.FindById(ExamineCreatureExtraListId);
                    if (examineCreatureExtraEl != null)
                    {
                        examineCreatureExtraEl.ClipChildren = true;
                        examineCreatureExtraEl.CustomDraw = DrawExamineCreatureExtra;
                        BindScroll(examineCreatureExtraEl, null, examineScroll);
                    }
                    examineCreatureSubpanelEl = examineCreaturePage.FindById(ExamineCreatureSubpanelId);
                    examineCreatureSpeciesEl = examineCreaturePage.FindById(ExamineCreatureSpeciesId);
                    examineCharSubpanelEl = examineCreaturePage.FindById(ExamineCharSubpanelId);
                    examineCharHeritageEl = examineCreaturePage.FindById(ExamineCharHeritageId);
                    examineCharProfessionEl = examineCreaturePage.FindById(ExamineCharProfessionId);
                    examineCharPkEl = examineCreaturePage.FindById(ExamineCharPkId);
                    examineCharAllegianceEl = examineCreaturePage.FindById(ExamineCharAllegianceId);
                }

                if (examineSpellPage != null)
                {
                    examineSpellSchoolEl = examineSpellPage.FindById(ExamineSpellSchoolId);
                    examineSpellIconEl = examineSpellPage.FindById(ExamineSpellIconId);
                    examineSpellManaEl = examineSpellPage.FindById(ExamineSpellManaId);
                    examineSpellDurationEl = examineSpellPage.FindById(ExamineSpellDurationId);
                    examineSpellRangeEl = examineSpellPage.FindById(ExamineSpellRangeId);
                    examineSpellTextEl = examineSpellPage.FindById(ExamineSpellTextId);
                    if (examineSpellTextEl != null)
                    {
                        examineSpellTextEl.ClipChildren = true;
                        examineSpellTextEl.CustomDraw = DrawExamineSpellText;
                        examineSpellScrollEl = examineSpellPage.FindById(ExamineSpellScrollId);
                        BindScroll(examineSpellTextEl, examineSpellScrollEl, examineScroll);
                    }
                    examineSpellFormulaEl = examineSpellPage.FindById(ExamineSpellFormulaListId);
                    if (examineSpellFormulaEl != null)
                    {
                        spellFormulaListX = examineSpellFormulaEl.AuthoredX;
                        spellFormulaIconWidth = examineSpellFormulaEl.AuthoredWidth;
                    }
                }
                root.AddChild(examine);
            }
        }

        private bool HandleExaminePortraitMouseDown(int x, int y)
        {
            if (IsExamineCreatureViewportActive && ExamineCreatureViewportRect.Contains(x, y))
            {
                BlurTextInputs();
                draggingExaminePortrait = true;
                portraitDragLastX = x;
                return true;
            }
            return false;
        }
    }
}
