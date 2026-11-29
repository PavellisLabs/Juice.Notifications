namespace Juice.Notifications.Data.Dialect
{
    /// <summary>A provider's reading of its own errors, added to <see cref="DbConflicts"/> after the built-in PostgreSQL one.</summary>
    public interface IDbErrorClassifier
    {
        DbConflict? Classify(Exception ex);

        bool IsConnectionFailure(Exception ex);
    }
}
