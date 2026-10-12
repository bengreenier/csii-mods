namespace Chirpy.Data
{
    // A kind of thing the list tool enumerates (hospitals, schools, ...). The
    // game side supplies how to find and summarise them; core only names them.
    public sealed class ListKind
    {
        // Lower-case id, the value of list's "kind" enum.
        public string Id;
        // One line, listed in list's description.
        public string Description;
        // Shown in the chat: "Listed <title>".
        public string Title;
    }
}
