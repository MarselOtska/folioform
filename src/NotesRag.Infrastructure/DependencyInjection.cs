using Amazon;
using Amazon.S3;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NotesRag.Core.Abstractions;
using NotesRag.Core.Ingestion;
using NotesRag.Core.Options;
using NotesRag.Core.Rag;
using NotesRag.Infrastructure.Extraction;
using NotesRag.Infrastructure.Persistence;
using NotesRag.Infrastructure.Providers;
using NotesRag.Infrastructure.Storage;
using Qdrant.Client;
using StackExchange.Redis;

namespace NotesRag.Infrastructure;

public static class DependencyInjection
{
    /// <summary>Registers the RAG core and every adapter. Used by both the API and the worker.</summary>
    public static IServiceCollection AddNotesRag(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<RagOptions>().Bind(configuration.GetSection(RagOptions.SectionName));
        services.AddOptions<LlmOptions>().Bind(configuration.GetSection(LlmOptions.SectionName));
        services.AddOptions<EmbeddingOptions>().Bind(configuration.GetSection(EmbeddingOptions.SectionName));
        services.AddOptions<RerankerOptions>().Bind(configuration.GetSection(RerankerOptions.SectionName));
        services.AddOptions<QdrantOptions>().Bind(configuration.GetSection(QdrantOptions.SectionName));
        services.AddOptions<RedisOptions>().Bind(configuration.GetSection(RedisOptions.SectionName));
        services.AddOptions<StorageOptions>().Bind(configuration.GetSection(StorageOptions.SectionName));

        services.AddSingleton<IConnectionMultiplexer>(sp =>
            ConnectionMultiplexer.Connect(sp.GetRequiredService<IOptions<RedisOptions>>().Value.ConnectionString));

        services.AddSingleton(sp =>
        {
            var q = sp.GetRequiredService<IOptions<QdrantOptions>>().Value;
            var uri = new Uri(q.Url);
            return new QdrantClient(uri.Host, uri.Port, uri.Scheme == Uri.UriSchemeHttps, q.ApiKey);
        });

        services.AddSingleton<IAmazonS3>(sp =>
            new AmazonS3Client(RegionEndpoint.GetBySystemName(sp.GetRequiredService<IOptions<StorageOptions>>().Value.Region)));

        services.AddHttpClient<IEmbeddingProvider, TeiEmbeddingProvider>();
        services.AddHttpClient<IReranker, JinaReranker>();
        services.AddHttpClient<ILlmClient, GroqChatClient>();

        services.AddSingleton<IFileStorage, S3FileStorage>();
        services.AddSingleton<IDocumentTextExtractor, DocumentTextExtractor>();
        services.AddSingleton<IVectorStore, QdrantVectorStore>();
        services.AddSingleton<ISessionStore, RedisSessionStore>();
        services.AddSingleton<IJobQueue, RedisJobQueue>();

        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<RagService>();
        services.AddSingleton<IngestionPipeline>();

        services.AddHostedService<VectorStoreBootstrapper>();
        return services;
    }
}
