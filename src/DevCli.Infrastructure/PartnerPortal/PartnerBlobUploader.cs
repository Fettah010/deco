using System.Net.Http.Headers;
using DevCli.Core;

namespace DevCli.Infrastructure.PartnerPortal;

/// <summary>
/// Direct Azure Storage uploader used for headless screenshot and
/// `.msixupload` package transfers against Partner Center SAS URLs.
/// </summary>
public sealed class PartnerBlobUploader
{
    /// <summary>Captured SPA xfus block-upload API version header.</summary>
    internal const string BlobApiVersion = "2026-06-06";

    private readonly HttpClient _http;

    public PartnerBlobUploader(HttpClient http)
    {
        ArgumentNullException.ThrowIfNull(http);
        _http = http;
    }

    public async Task UploadFileAsync(
        string sasUploadUrl,
        string filePath,
        string contentType = "application/octet-stream",
        Func<TimeSpan, CancellationToken, Task>? delay = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sasUploadUrl);
        if (!File.Exists(filePath))
        {
            throw new DecoException($"Upload file not found: {filePath}", "store-upload-failed");
        }

        using HttpResponseMessage resp = await PartnerHttpResilience.SendWithRetryAsync(
            _http,
            () =>
            {
                var req = new HttpRequestMessage(HttpMethod.Put, sasUploadUrl);
                req.Headers.TryAddWithoutValidation("x-ms-blob-type", "BlockBlob");
                var content = new StreamContent(File.OpenRead(filePath));
                content.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
                req.Content = content;
                return req;
            },
            ct,
            delay: delay,
            authFailureReason: "store-upload-failed",
            authFailureExitCode: ExitCodes.Error).ConfigureAwait(false);

        if (!resp.IsSuccessStatusCode)
        {
            await ThrowUploadFailureAsync(resp, sasUploadUrl, ct).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Uploads one xfus block segment via Put Block (<c>comp=block&amp;blockid=…</c>).
    /// The file is streamed from <paramref name="offset"/> for <paramref name="length"/> bytes.
    /// </summary>
    public async Task UploadBlockAsync(
        string blockUrl,
        string filePath,
        long offset,
        long length,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(blockUrl);
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        if (!File.Exists(filePath))
        {
            throw new DecoException($"Upload file not found: {filePath}", "store-upload-failed");
        }

        long fileLength = new FileInfo(filePath).Length;
        if (offset < 0 || length < 0 || offset + length > fileLength)
        {
            throw new DecoException(
                $"Upload block range [{offset}, {offset + length}) is outside '{filePath}' ({fileLength} bytes).",
                "store-upload-failed");
        }

        using HttpResponseMessage resp = await PartnerHttpResilience.SendWithRetryAsync(
            _http,
            () =>
            {
                var req = new HttpRequestMessage(HttpMethod.Put, blockUrl);
                req.Headers.TryAddWithoutValidation("Accept", "application/xml");
                req.Headers.TryAddWithoutValidation("x-ms-version", BlobApiVersion);
                req.Headers.TryAddWithoutValidation("x-ms-client-request-id", Guid.NewGuid().ToString());
                req.Headers.TryAddWithoutValidation("Origin", "https://partner.microsoft.com");
                req.Headers.TryAddWithoutValidation("Referer", "https://partner.microsoft.com/");
                var content = new StreamContent(new FileSegmentStream(filePath, offset, length));
                content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
                req.Content = content;
                return req;
            },
            ct,
            authFailureReason: "store-upload-failed",
            authFailureExitCode: ExitCodes.Error).ConfigureAwait(false);

        if (!resp.IsSuccessStatusCode)
        {
            await ThrowUploadFailureAsync(resp, blockUrl, ct).ConfigureAwait(false);
        }
    }

    private static async Task ThrowUploadFailureAsync(
        HttpResponseMessage resp,
        string url,
        CancellationToken ct)
    {
        string body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        string safeUrl = PartnerSecretRedactor.Redact(url);
        throw new DecoException(
            $"Blob upload failed for '{safeUrl}' (HTTP {(int)resp.StatusCode}): {PartnerHttpResilience.TruncateAndScrub(body)}",
            "store-upload-failed");
    }

    private sealed class FileSegmentStream : Stream
    {
        private readonly FileStream _inner;
        private readonly long _length;
        private long _position;

        public FileSegmentStream(string path, long offset, long length)
        {
            _inner = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
            _inner.Seek(offset, SeekOrigin.Begin);
            _length = length;
        }

        public override bool CanRead => true;

        public override bool CanSeek => true;

        public override bool CanWrite => false;

        public override long Length => _length;

        public override long Position
        {
            get => _position;
            set
            {
                if (value < 0 || value > _length)
                {
                    throw new ArgumentOutOfRangeException(nameof(value));
                }

                _inner.Seek(value - _position, SeekOrigin.Current);
                _position = value;
            }
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            int toRead = ClampCount(count);
            if (toRead == 0)
            {
                return 0;
            }

            int read = _inner.Read(buffer, offset, toRead);
            _position += read;
            return read;
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            int toRead = ClampCount(buffer.Length);
            if (toRead == 0)
            {
                return 0;
            }

            int read = await _inner.ReadAsync(buffer[..toRead], cancellationToken).ConfigureAwait(false);
            _position += read;
            return read;
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override long Seek(long offset, SeekOrigin origin)
        {
            long target = origin switch
            {
                SeekOrigin.Begin => offset,
                SeekOrigin.Current => _position + offset,
                SeekOrigin.End => _length + offset,
                _ => throw new ArgumentOutOfRangeException(nameof(origin)),
            };
            Position = target;
            return _position;
        }

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _inner.Dispose();
            }

            base.Dispose(disposing);
        }

        private int ClampCount(int requested)
        {
            long remaining = _length - _position;
            if (remaining <= 0)
            {
                return 0;
            }

            return (int)Math.Min(requested, remaining);
        }
    }
}
