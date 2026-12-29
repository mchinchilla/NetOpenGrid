using System.Runtime.CompilerServices;
using Npgsql;
using NetOpenGrid.Application.Keyset;
using NetOpenGrid.Domain;
using NetOpenGrid.Domain.GridQuerying;
using NetOpenGrid.Domain.Results;

namespace NetOpenGrid.Persistence.Npgsql;

/// <summary>
/// The database a call of <see cref="NpgsqlGridDataSource{TRow}"/> reads, for a host whose tenants do not
/// all live in the same one. Asked once per connection the call opens, with the tenant taken from
/// <see cref="GridQuery.Context"/> (the request's services, never a route or query value the browser can
/// change). The host owns the data sources it returns: they are not disposed here. Throwing fails the call.
/// </summary>
public delegate ValueTask<NpgsqlDataSource> NpgsqlGridDatabase(GridQuery query, CancellationToken cancellationToken);

/// <summary>
/// What runs first in the transaction of every call of a scoped <see cref="NpgsqlGridDataSource{TRow}"/>,
/// before anything is read: typically <c>SELECT set_config('app.tenant_id', @tenant, true)</c> with
/// the tenant taken from <see cref="GridQuery.Context"/> (the request's services, never a route or
/// query value the browser can change). Throwing fails the call.
/// </summary>
public delegate ValueTask NpgsqlGridScope(
    NpgsqlConnection connection,
    NpgsqlTransaction transaction,
    GridQuery query,
    CancellationToken cancellationToken);

public sealed partial class NpgsqlGridDataSource<TRow>
{
    private const string CursorSavepoint = "nog_cursor";

    /// <summary>
    /// The page <see cref="GridQuery.Cursor"/> points at, the first one without a cursor (or with one
    /// it cannot use: <see cref="GridKeysetPage.CursorRejected"/>). No OFFSET, and a count only up to
    /// the grid's keyset count cap, when it has one.
    /// </summary>
    public async ValueTask<PageResult<TRow>> LoadKeysetAsync(GridQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        var plan = GridKeysetPlan<TRow>.Create(_options, query)
            ?? throw new GridConfigurationException($"Grid '{_options.Id}' has no keyset paging. Call WithKeysetPaging(...) on its options.");

        var size = PageSize(query);
        var (where, parameters) = GridSqlBuilder.BuildWhere(_map, query, null, _options.TimeZone);

        var hasCursor = plan.TryReadCursor(query.Cursor, out var backward, out var cursor);
        var rejected = !hasCursor && !string.IsNullOrEmpty(query.Cursor);

        var session = await OpenAsync(query, cancellationToken);
        try
        {
            return await ReadKeysetPageAsync(query, plan, size, where, parameters, hasCursor, backward, cursor, rejected, session, cancellationToken);
        }
        finally
        {
            await session.DisposeAsync();
        }
    }

    private async ValueTask<PageResult<TRow>> ReadKeysetPageAsync(
        GridQuery query,
        GridKeysetPlan<TRow> plan,
        int size,
        string where,
        IReadOnlyList<NpgsqlParameter> parameters,
        bool hasCursor,
        bool backward,
        object?[] cursor,
        bool rejected,
        Session session,
        CancellationToken cancellationToken)
    {
        List<TRow> rows;
        if (hasCursor)
        {
            if (session.Transaction is { } savepoint)
            {
                await savepoint.SaveAsync(CursorSavepoint, cancellationToken);
            }

            try
            {
                rows = await ReadKeysetAsync(session.Connection, plan, where, parameters, cursor, backward, size + 1, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException && !cancellationToken.IsCancellationRequested)
            {
                // The cursor's values had the right types and still could not be used (a forged
                // token: a NUL inside a text, which PostgreSQL refuses; an offset that is not zero
                // for a timestamptz, which Npgsql refuses while writing it). The page is read again
                // without it: back at the savepoint, because the error aborted the transaction, or
                // on a new connection with the scope run again, because Npgsql breaks the one it
                // could not write to. A fault that is not the cursor's fails this second read too
                // and is thrown from there.
                await session.RecoverAsync(query, this, cancellationToken);

                hasCursor = false;
                backward = false;
                rejected = true;
                rows = await ReadKeysetAsync(session.Connection, plan, where, parameters, null, false, size + 1, cancellationToken);
            }
        }
        else
        {
            rows = await ReadKeysetAsync(session.Connection, plan, where, parameters, null, false, size + 1, cancellationToken);
        }

        var more = rows.Count > size;
        if (more)
        {
            rows.RemoveAt(rows.Count - 1);
        }

        bool hasPrevious;
        bool hasNext;

        if (hasCursor && (rows.Count == 0 || (backward && !more && rows.Count < size)))
        {
            // The rows this cursor pointed at are gone (deleted, or filtered out since), or going back
            // ran into the start with less than a page: the first page instead of a stub.
            rows = await ReadKeysetAsync(session.Connection, plan, where, parameters, null, false, size + 1, cancellationToken);
            hasNext = rows.Count > size;
            if (hasNext)
            {
                rows.RemoveAt(rows.Count - 1);
            }

            hasPrevious = false;
        }
        else if (hasCursor && backward)
        {
            rows.Reverse();
            hasPrevious = more;
            hasNext = true;     // the row the cursor came from
        }
        else
        {
            hasPrevious = hasCursor;
            hasNext = more;
        }

        var total = rows.Count;
        var capped = false;
        var countKind = hasPrevious || hasNext ? GridKeysetCount.Unknown : GridKeysetCount.Exact;

        if (_options.Keyset!.CountCap is { } cap && countKind != GridKeysetCount.Exact)
        {
            total = await CountUpToAsync(session.Connection, where, parameters, cap, cancellationToken);
            capped = total > cap;
            countKind = GridKeysetCount.Bounded;
        }

        await session.CompleteAsync(cancellationToken);

        return new PageResult<TRow>(rows, total, PageRequest.FirstPage, size)
        {
            TotalCountIsCapped = capped,
            Keyset = new GridKeysetPage(
                hasPrevious,
                hasNext,
                hasPrevious && rows.Count > 0 ? plan.CreateCursor(rows[0], backward: true) : null,
                hasNext && rows.Count > 0 ? plan.CreateCursor(rows[^1], backward: false) : null,
                countKind)
            {
                CursorRejected = rejected
            }
        };
    }

    /// <summary>
    /// Every filtered row in the grid's order (the keyset order on a keyset grid), read as it comes:
    /// the export of a keyset grid. One connection, and one transaction with a scope, for the whole read.
    /// </summary>
    public async IAsyncEnumerable<TRow> StreamAsync(GridQuery query, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        var (where, parameters) = GridSqlBuilder.BuildWhere(_map, query, null, _options.TimeZone);
        var orderBy = GridKeysetPlan<TRow>.Create(_options, query) is { } plan
            ? NpgsqlGridKeyset.OrderBy(plan, _keysetParts, backward: false)
            : GridSqlBuilder.BuildOrderBy(_map, query);

        await using var session = await OpenAsync(query, cancellationToken);
        await using var cmd = CreateCommand(session.Connection, $"{_map.Projection} {where} {orderBy}", parameters);
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);

        var columns = BindColumns<TRow>(reader);
        while (await reader.ReadAsync(cancellationToken))
        {
            yield return ReadRow<TRow>(reader, columns);
        }

        await reader.DisposeAsync();
        await session.CompleteAsync(cancellationToken);
    }

    /// <summary><c>SELECT COUNT(*) FROM (… LIMIT limit + 1)</c>: never reads past the limit.</summary>
    public async ValueTask<int> CountUpToAsync(GridQuery query, int limit, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        var (where, parameters) = GridSqlBuilder.BuildWhere(_map, query, null, _options.TimeZone);
        await using var session = await OpenAsync(query, cancellationToken);
        var count = await CountUpToAsync(session.Connection, where, parameters, limit, cancellationToken);
        await session.CompleteAsync(cancellationToken);
        return count;
    }

    private async Task<List<TRow>> ReadKeysetAsync(
        NpgsqlConnection connection,
        GridKeysetPlan<TRow> plan,
        string where,
        IReadOnlyList<NpgsqlParameter> parameters,
        object?[]? cursor,
        bool backward,
        int take,
        CancellationToken cancellationToken)
    {
        var orderBy = NpgsqlGridKeyset.OrderBy(plan, _keysetParts, backward);
        var seek = new List<NpgsqlParameter>();
        string?[] segments = cursor is null
            ? [null]
            : [.. NpgsqlGridKeyset.Seek(plan, _keysetParts, cursor, backward, seek)];

        var rows = new List<TRow>();
        foreach (var segment in segments)
        {
            if (rows.Count >= take)
            {
                break;
            }

            var sql = segment is null
                ? $"{_map.Projection} {where} {orderBy} LIMIT @__limit"
                : $"{_map.Projection} {where} AND ({segment}) {orderBy} LIMIT @__limit";

            await using var cmd = CreateCommand(connection, sql, parameters);
            foreach (var value in seek)
            {
                cmd.Parameters.Add((NpgsqlParameter)value.Clone());
            }

            cmd.Parameters.Add(new NpgsqlParameter("__limit", take - rows.Count));

            await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
            rows.AddRange(await MapRowsAsync<TRow>(reader, cancellationToken));
        }

        return rows;
    }

    private async Task<int> CountUpToAsync(
        NpgsqlConnection connection, string where, IReadOnlyList<NpgsqlParameter> parameters, int limit, CancellationToken cancellationToken)
    {
        var bound = limit >= int.MaxValue ? int.MaxValue : Math.Max(limit, 0) + 1;
        var sql = $"SELECT COUNT(*)::int FROM (SELECT 1 FROM ({_map.Projection} {where}) AS src LIMIT @__bound) AS t";

        await using var cmd = CreateCommand(connection, sql, parameters);
        cmd.Parameters.Add(new NpgsqlParameter("__bound", bound));
        return (int)(await cmd.ExecuteScalarAsync(cancellationToken))!;
    }

    private int PageSize(GridQuery query)
    {
        var requested = query.Paging.PageSize > 0 ? query.Paging.PageSize : Math.Min(_options.DefaultPageSize, _options.MaxPageSize);
        return new PageRequest(PageRequest.FirstPage, requested).Normalized(_options.MaxPageSize).PageSize;
    }

    /// <summary>
    /// A connection for one call. With a scope: a transaction begun on it and the scope run in it,
    /// so every command of the call sees what the scope set; the session commits when the call
    /// completes and rolls back when it is disposed first. A scope that fails releases both.
    /// </summary>
    private async ValueTask<Session> OpenAsync(GridQuery query, CancellationToken cancellationToken)
    {
        var dataSource = _dataSource ?? await _database!(query, cancellationToken);
        var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        if (_scope is null)
        {
            return new Session(connection, null);
        }

        NpgsqlTransaction? transaction = null;
        try
        {
            transaction = await connection.BeginTransactionAsync(cancellationToken);
            await _scope(connection, transaction, query, cancellationToken);
            return new Session(connection, transaction);
        }
        catch
        {
            if (transaction is not null)
            {
                await transaction.DisposeAsync();
            }

            await connection.DisposeAsync();
            throw;
        }
    }

    private sealed class Session(NpgsqlConnection connection, NpgsqlTransaction? transaction) : IAsyncDisposable
    {
        private bool _completed;
        private NpgsqlConnection _connection = connection;
        private NpgsqlTransaction? _transaction = transaction;

        public NpgsqlConnection Connection => _connection;

        public NpgsqlTransaction? Transaction => _transaction;

        /// <summary>
        /// After a failed command: the same connection back at <see cref="CursorSavepoint"/> when it
        /// is still open, or a new one (with the scope run again) when the failure broke it.
        /// </summary>
        public async ValueTask RecoverAsync(GridQuery query, NpgsqlGridDataSource<TRow> source, CancellationToken cancellationToken)
        {
            if (_connection.FullState == System.Data.ConnectionState.Open)
            {
                if (_transaction is not null)
                {
                    await _transaction.RollbackAsync(CursorSavepoint, cancellationToken);
                }

                return;
            }

            await DisposeAsync();
            var fresh = await source.OpenAsync(query, cancellationToken);
            _connection = fresh._connection;
            _transaction = fresh._transaction;
        }

        public async ValueTask CompleteAsync(CancellationToken cancellationToken)
        {
            if (_transaction is not null && !_completed)
            {
                _completed = true;
                await _transaction.CommitAsync(cancellationToken);
            }
        }

        public async ValueTask DisposeAsync()
        {
            if (_transaction is not null)
            {
                await _transaction.DisposeAsync();
            }

            await _connection.DisposeAsync();
        }
    }
}
