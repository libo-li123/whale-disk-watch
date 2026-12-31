namespace WhaleDiskWatch.Core
{
    public interface IDiskCollector
    {
        StorageSnapshot Collect();
    }
}
