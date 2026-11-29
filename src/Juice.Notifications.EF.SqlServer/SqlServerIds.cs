namespace Juice.Notifications.Data.SqlServer
{
    /// <summary>
    /// Ids on SQL Server (phase 4b, owner decision 1): every Guid is a <c>binary(16)</c> in RFC 4122 order (the string form's order, big-endian),
    /// so byte order is time order for UUIDv7 as it is on PostgreSQL. A <c>uniqueidentifier</c> sorts by its last six bytes first, which would
    /// break newest-first paging and the callback's "latest delivery", and compares unequal to a <c>binary(16)</c> without an error.
    /// <para>In raw SQL an id goes in only through <see cref="Param"/> (a <c>byte[]</c>) or, inside a JSON array, as <see cref="Hex"/>. A
    /// <see cref="System.Data.DbType.Guid"/> parameter is a bug: it would be compared with a <c>binary(16)</c> column and match no row.</para>
    /// </summary>
    public static class SqlServerIds
    {
        /// <summary>The 16 bytes the column holds.</summary>
        public static byte[] Param(Guid id) => id.ToByteArray(bigEndian: true);

        public static byte[]? ParamOrNull(Guid? id) => id is { } value ? Param(value) : null;

        /// <summary>An id read from a <c>binary(16)</c> column.</summary>
        public static Guid Read(byte[] bytes) => new(bytes, bigEndian: true);

        /// <summary>The 32 hex digits (<c>CONVERT(binary(16), x, 2)</c> turns them back into the column's bytes), for ids sent as JSON.</summary>
        public static string Hex(Guid id) => Convert.ToHexStringLower(Param(id));
    }
}
