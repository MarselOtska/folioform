using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.Extensions.Options;
using NotesRag.Core.Abstractions;
using NotesRag.Core.Options;

namespace NotesRag.Infrastructure.Storage;

/// <summary>Replaces the Node backend's PutObjectCommand and the AI service's s3.download_file.</summary>
public sealed class S3FileStorage(IAmazonS3 s3, IOptions<StorageOptions> options) : IFileStorage
{
    private readonly string _bucket = options.Value.Bucket;

    public async Task UploadAsync(string key, byte[] content, string contentType, CancellationToken ct)
    {
        using var body = new MemoryStream(content, writable: false);
        await s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = _bucket,
            Key = key,
            InputStream = body,
            ContentType = contentType,
        }, ct);
    }

    public async Task<byte[]> DownloadAsync(string key, CancellationToken ct)
    {
        using var response = await s3.GetObjectAsync(new GetObjectRequest
        {
            BucketName = _bucket,
            Key = key,
        }, ct);

        using var buffer = new MemoryStream();
        await response.ResponseStream.CopyToAsync(buffer, ct);
        return buffer.ToArray();
    }
}
