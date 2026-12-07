using System.Collections.ObjectModel;

namespace Io.Nekohasekai.ScreenSharing.App;

internal static class ObservableCollectionSync
{
    public static void Sync<TItem, TSource>(
        ObservableCollection<TItem> items,
        IReadOnlyList<TSource> sources,
        Func<TItem, TSource, bool> matches,
        Func<TSource, TItem> create,
        Action<TItem, TSource> update)
    {
        for (var index = 0; index < sources.Count; index++)
        {
            var source = sources[index];
            var existing = -1;
            for (var candidate = index; candidate < items.Count; candidate++)
            {
                if (matches(items[candidate], source))
                {
                    existing = candidate;
                    break;
                }
            }
            if (existing < 0)
            {
                items.Insert(index, create(source));
                continue;
            }
            if (existing != index)
            {
                items.Move(existing, index);
            }
            update(items[index], source);
        }
        while (items.Count > sources.Count)
        {
            items.RemoveAt(items.Count - 1);
        }
    }
}
