using CloudShell.BlobStorageService;

var builder = WebApplication.CreateBuilder(args);
var app = BlobStorageHost.Build(builder);
await app.RunAsync();
