using NotesRag.Infrastructure;
using NotesRag.Worker;

var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddNotesRag(builder.Configuration);
builder.Services.AddHostedService<IngestionWorker>();

builder.Build().Run();
