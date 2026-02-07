using DocSearch.Services;

var builder = WebApplication.CreateBuilder(args);

// Add services
builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new() 
    { 
        Title = "Document Search API", 
        Version = "v1",
        Description = "API for searching text in PDF and image documents using OCR and GPT-4 Vision"
    });
});

// Register HttpClient and DocumentSearchService
builder.Services.AddHttpClient<DocumentSearchService>();

// Configure request size limits for file uploads
builder.Services.Configure<Microsoft.AspNetCore.Http.Features.FormOptions>(options =>
{
    options.MultipartBodyLengthLimit = 50_000_000; // 50MB
});

var app = builder.Build();

// Configure pipeline
app.UseSwagger();
app.UseSwaggerUI();

app.MapControllers();

// Simple root endpoint
app.MapGet("/", () => Results.Redirect("/swagger"));

app.Run();
