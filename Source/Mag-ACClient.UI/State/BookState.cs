using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

using ACE.DatLoader;
using ACE.DatLoader.Entity;
using ACE.DatLoader.FileTypes;
using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using Mag_ACClient.Assets;

namespace Mag_ACClient.UI
{
    public sealed class BookPageEntry
    {
        public uint AuthorId { get; init; }
        public string AuthorName { get; init; } = string.Empty;
        public bool IgnoreAuthor { get; init; }
        public string Text { get; set; }
        public bool Loaded { get; set; }
    }

    public sealed class BookState
    {
        public uint BookId { get; set; }
        public string Title { get; set; } = string.Empty;
        public int MaxPages { get; set; }
        public int MaxCharactersPerPage { get; set; } = 1000;
        public int CurrentPageIndex { get; set; }
        public List<BookPageEntry> Pages { get; } = new List<BookPageEntry>();
        public string EditText { get; set; } = string.Empty;
        public bool Dirty { get; set; }
        public bool IsCurrentPageNewlyAddedBlank { get; set; }
        public uint PlayerId { get; set; }
        public bool IsOpen => BookId != 0;

        public BookPageEntry CurrentPage => CurrentPageIndex >= 0 && CurrentPageIndex < Pages.Count ? Pages[CurrentPageIndex] : null;

        public bool CanEditCurrentPage
        {
            get
            {
                var page = CurrentPage;
                return page != null && (page.IgnoreAuthor || (PlayerId != 0 && page.AuthorId == PlayerId));
            }
        }

        // Retail gmBookUI::SetCurPage only blocks adding past the last page when the current last page is blank and authored by the player.
        public bool CanAddPage => MaxPages > 0
            && Pages.Count < MaxPages
            && !(CurrentPage != null
                && CurrentPageIndex == Pages.Count - 1
                && CurrentPage.AuthorId == PlayerId
                && string.IsNullOrWhiteSpace(EditText));

        public void Clear()
        {
            BookId = 0;
            Title = string.Empty;
            MaxPages = 0;
            CurrentPageIndex = 0;
            Pages.Clear();
            EditText = string.Empty;
            Dirty = false;
            IsCurrentPageNewlyAddedBlank = false;
        }
    }
}
