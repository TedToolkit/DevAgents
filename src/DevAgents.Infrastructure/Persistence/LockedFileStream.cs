// -----------------------------------------------------------------------
// <copyright file="LockedFileStream.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Infrastructure.Persistence;

internal sealed class LockedFileStream(FileStream inner, SemaphoreSlim inProcessGate) : Stream
{
    private int _released;

    public override bool CanRead
    {
        get
        {
            return inner.CanRead;
        }
    }

    public override bool CanSeek
    {
        get
        {
            return inner.CanSeek;
        }
    }

    public override bool CanWrite
    {
        get
        {
            return inner.CanWrite;
        }
    }

    public override long Length
    {
        get
        {
            return inner.Length;
        }
    }

    public override long Position
    {
        get
        {
            return inner.Position;
        }

        set
        {
            inner.Position = value;
        }
    }

    public override void Flush()
    {
        inner.Flush();
    }

    public override Task FlushAsync(CancellationToken cancellationToken)
    {
        return inner.FlushAsync(cancellationToken);
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        return inner.Read(buffer, offset, count);
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    {
        return inner.ReadAsync(buffer, offset, count, cancellationToken);
    }

    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        return inner.ReadAsync(buffer, cancellationToken);
    }

    public override long Seek(long offset, SeekOrigin origin)
    {
        return inner.Seek(offset, origin);
    }

    public override void SetLength(long value)
    {
        inner.SetLength(value);
    }

    public override void Write(byte[] buffer, int offset, int count)
    {
        inner.Write(buffer, offset, count);
    }

    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    {
        return inner.WriteAsync(buffer, offset, count, cancellationToken);
    }

    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        return inner.WriteAsync(buffer, cancellationToken);
    }

    protected override void Dispose(bool disposing)
    {
        try
        {
            (disposing ? inner : Null).Dispose();
        }
        finally
        {
            ReleaseGateOnce();
            base.Dispose(disposing);
        }
    }

    public override async ValueTask DisposeAsync()
    {
        try
        {
            await inner.DisposeAsync().ConfigureAwait(false);
        }
        finally
        {
            ReleaseGateOnce();
            await base.DisposeAsync().ConfigureAwait(false);
        }
    }

    private void ReleaseGateOnce()
    {
        if (Interlocked.Exchange(ref _released, 1) != 0)
        {
            return;
        }

        inProcessGate.Release();
    }
}