using System.Collections.Generic;

namespace Mag_ACClient.UI
{
    public sealed class BookPageEntry
    {
        public uint AuthorId { get; init; }
        public string AuthorName { get; init; } = string.Empty;
        public bool IgnoreAuthor { get; init; }
        /// <summary>The author's account as the server sent it; null on a page added here.</summary>
        public string AuthorAccount { get; init; }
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
        public bool RequestPending { get; set; }
        /// <summary>The book object's name, which the title isn't when someone inscribed it.</summary>
        public string ObjectName { get; set; } = string.Empty;
        public uint PlayerId { get; set; }
        /// <summary>Whether the reader is a PSR, who is shown each author's account.</summary>
        public bool ShowsAuthorAccounts { get; set; }
        public bool IsOpen => BookId != 0;

        public BookPageEntry CurrentPage => CurrentPageIndex >= 0 && CurrentPageIndex < Pages.Count ? Pages[CurrentPageIndex] : null;

        public bool CanEditCurrentPage
        {
            get
            {
                var page = CurrentPage;
                return page != null && page.Loaded && (page.IgnoreAuthor || (PlayerId != 0 && page.AuthorId == PlayerId));
            }
        }

        public bool IsOwnBlankPage => CurrentPage is { } page && page.AuthorId == PlayerId && string.IsNullOrWhiteSpace(EditText);

        public void Clear()
        {
            BookId = 0;
            Title = string.Empty;
            MaxPages = 0;
            CurrentPageIndex = -1;
            ObjectName = string.Empty;
            Pages.Clear();
            EditText = string.Empty;
            RequestPending = false;
        }
    }
}
