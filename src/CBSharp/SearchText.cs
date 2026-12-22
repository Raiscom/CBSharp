using System;

namespace CBSharp;

internal static class SearchText
{
    // The same physical keys on the US and Russian layouts, shifted punctuation last.
    private const string Latin = "`qwertyuiop[]asdfghjkl;'zxcvbnm,./~{}:\"<>?";
    private const string Cyrillic = "ёйцукенгшщзхъфывапролджэячсмитьбю.ёхъжэбю,";

    // Replace returns the original string when there is nothing to change.
    internal static string Fold(string text) => text.Replace('ё', 'е').Replace('Ё', 'Е');

    // "ghbdtn" becomes "привет" and "пше" becomes "git". Letter case is not preserved.
    internal static string SwapLayout(string text)
    {
        bool russian = text.AsSpan().IndexOfAnyInRange('Ѐ', 'ӿ') >= 0;
        var (from, to) = russian ? (Cyrillic, Latin) : (Latin, Cyrillic);
        return string.Create(text.Length, (text, from, to), static (output, state) =>
        {
            for (int i = 0; i < output.Length; i++)
            {
                int key = state.from.IndexOf(char.ToLowerInvariant(state.text[i]));
                output[i] = key < 0 ? state.text[i] : state.to[key];
            }
        });
    }
}
