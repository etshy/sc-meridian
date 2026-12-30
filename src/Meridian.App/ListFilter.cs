using System.Globalization;
using Meridian.Core;
namespace Meridian.App;

/// <summary>Without text, the layers decide. With text, everything is searched, even what is hidden.</summary>
public static class ListFilter
{
    public static IEnumerable<Place> Places(IEnumerable<Place> all, string text, ISet<string> hidden) =>
        Pick(all, text, hidden, p => p.Category, p => [p.Name, p.Where]);

    public static IEnumerable<SavedPoint> Points(IEnumerable<SavedPoint> all, string text, ISet<string> hidden) =>
        Pick(all, text, hidden, p => p.Category, p => [p.Name, p.Category, p.Note]);

    static IEnumerable<T> Pick<T>(IEnumerable<T> all, string text, ISet<string> hidden, Func<T, string> category, Func<T, string?[]> texts)
    {
        var words = text.Trim();
        return words.Length == 0 ? all.Where(x => !hidden.Contains(category(x))) : all.Where(x => texts(x).Any(t => t is not null && Has(t, words)));
    }

    static bool Has(string text, string words) => CultureInfo.CurrentCulture.CompareInfo.IndexOf(text, words, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;
}
