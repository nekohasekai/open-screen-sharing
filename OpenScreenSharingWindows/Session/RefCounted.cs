namespace Io.Nekohasekai.ScreenSharing.Session;

public abstract class RefCounted<TSelf> where TSelf : RefCounted<TSelf>
{
    private int _references = 1;

    public bool IsUniquelyReferenced => Volatile.Read(ref _references) == 1;

    public TSelf Retain()
    {
        while (true)
        {
            int current = Volatile.Read(ref _references);
            ObjectDisposedException.ThrowIf(current <= 0, this);
            if (Interlocked.CompareExchange(ref _references, current + 1, current) == current)
            {
                return (TSelf)this;
            }
        }
    }

    public void Release()
    {
        if (Interlocked.Decrement(ref _references) == 0)
        {
            Free(finalizing: false);
            GC.SuppressFinalize(this);
        }
    }

    protected abstract void Free(bool finalizing);

    ~RefCounted()
    {
        Free(finalizing: true);
    }
}
