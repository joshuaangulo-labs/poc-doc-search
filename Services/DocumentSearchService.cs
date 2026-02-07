using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Docnet.Core;
using Docnet.Core.Models;
using UglyToad.PdfPig;

namespace DocSearch.Services;

public record TextCheckResult(
    bool Found,
    List<TermMatch> Matches,
    int PageCount,
    int ProcessedPages,
    string Method // "text-extraction" or "vision-ocr"
);

public record TermMatch(
    string Term,
    bool Found,
    List<string> Contexts
);

public class DocumentSearchService
{
    private readonly HttpClient _httpClient;
    private readonly ILogger<DocumentSearchService> _logger;
    private readonly string? _openAiApiKey;

    public DocumentSearchService(
        HttpClient httpClient,
        ILogger<DocumentSearchService> logger,
        IConfiguration configuration)
    {
        _httpClient = httpClient;
        _logger = logger;
        _openAiApiKey = configuration["OpenAI:ApiKey"];
    }

    public async Task<TextCheckResult> CheckDocumentAsync(
        Stream fileStream,
        string fileName,
        string[] searchTerms,
        CancellationToken cancellationToken = default)
    {
        var extension = Path.GetExtension(fileName).ToLowerInvariant();
        
        // Handle images directly with Vision API
        if (IsImage(extension))
        {
            return await ProcessWithVisionApi(fileStream, searchTerms, cancellationToken);
        }
        
        // Handle PDFs - try text extraction first
        if (extension == ".pdf")
        {
            return await ProcessPdf(fileStream, searchTerms, cancellationToken);
        }

        throw new ArgumentException($"Unsupported file type: {extension}");
    }

    private async Task<TextCheckResult> ProcessPdf(
        Stream pdfStream,
        string[] searchTerms,
        CancellationToken cancellationToken)
    {
        // Copy stream to memory for multiple reads
        using var memoryStream = new MemoryStream();
        await pdfStream.CopyToAsync(memoryStream, cancellationToken);
        memoryStream.Position = 0;

        // Try text extraction first (for text-based PDFs)
        var extractedText = ExtractTextFromPdf(memoryStream);
        
        if (!string.IsNullOrWhiteSpace(extractedText))
        {
            _logger.LogInformation("PDF has extractable text, using direct search");
            var matches = SearchTextForTerms(extractedText, searchTerms);
            return new TextCheckResult(
                Found: matches.Any(m => m.Found),
                Matches: matches,
                PageCount: GetPdfPageCount(memoryStream),
                ProcessedPages: GetPdfPageCount(memoryStream),
                Method: "text-extraction"
            );
        }

        // Scanned PDF - use Vision API
        _logger.LogInformation("PDF appears to be scanned, using Vision API");
        memoryStream.Position = 0;
        return await ProcessScannedPdfWithVision(memoryStream, searchTerms, cancellationToken);
    }

    private string ExtractTextFromPdf(MemoryStream pdfStream)
    {
        try
        {
            pdfStream.Position = 0;
            using var document = PdfDocument.Open(pdfStream);
            var sb = new StringBuilder();
            
            foreach (var page in document.GetPages())
            {
                sb.AppendLine(page.Text);
            }
            
            return sb.ToString();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to extract text from PDF");
            return string.Empty;
        }
    }

    private int GetPdfPageCount(MemoryStream pdfStream)
    {
        try
        {
            pdfStream.Position = 0;
            using var document = PdfDocument.Open(pdfStream);
            return document.NumberOfPages;
        }
        catch
        {
            return 0;
        }
    }

    private List<TermMatch> SearchTextForTerms(string text, string[] searchTerms)
    {
        var results = new List<TermMatch>();
        
        foreach (var term in searchTerms)
        {
            var pattern = $@"(.{{0,50}}{Regex.Escape(term)}.{{0,50}})";
            var matches = Regex.Matches(text, pattern, RegexOptions.IgnoreCase);
            
            results.Add(new TermMatch(
                Term: term,
                Found: matches.Count > 0,
                Contexts: matches.Take(3).Select(m => m.Value.Trim()).ToList()
            ));
        }
        
        return results;
    }

    private async Task<TextCheckResult> ProcessScannedPdfWithVision(
        MemoryStream pdfStream,
        string[] searchTerms,
        CancellationToken cancellationToken)
    {
        var pageImages = await ConvertPdfToImages(pdfStream);
        var allMatches = new Dictionary<string, List<string>>();
        
        foreach (var term in searchTerms)
        {
            allMatches[term] = new List<string>();
        }

        foreach (var (imageBytes, pageNum) in pageImages.Select((img, i) => (img, i + 1)))
        {
            var pageResult = await AnalyzeImageWithVision(imageBytes, searchTerms, cancellationToken);
            
            foreach (var match in pageResult)
            {
                if (match.Found)
                {
                    allMatches[match.Term].AddRange(
                        match.Contexts.Select(c => $"[Page {pageNum}] {c}")
                    );
                }
            }
        }

        var matches = searchTerms.Select(term => new TermMatch(
            Term: term,
            Found: allMatches[term].Count > 0,
            Contexts: allMatches[term].Take(5).ToList()
        )).ToList();

        return new TextCheckResult(
            Found: matches.Any(m => m.Found),
            Matches: matches,
            PageCount: pageImages.Count,
            ProcessedPages: pageImages.Count,
            Method: "vision-ocr"
        );
    }

    private async Task<List<byte[]>> ConvertPdfToImages(MemoryStream pdfStream)
    {
        var images = new List<byte[]>();
        pdfStream.Position = 0;
        var pdfBytes = pdfStream.ToArray();

        using var docReader = DocLib.Instance.GetDocReader(pdfBytes, new PageDimensions(1200, 1600));
        
        for (int i = 0; i < docReader.GetPageCount(); i++)
        {
            using var pageReader = docReader.GetPageReader(i);
            var rawBytes = pageReader.GetImage();
            var width = pageReader.GetPageWidth();
            var height = pageReader.GetPageHeight();
            
            // Convert raw BGRA to PNG
            var pngBytes = ConvertRawToPng(rawBytes, width, height);
            images.Add(pngBytes);
        }

        return images;
    }

    private byte[] ConvertRawToPng(byte[] rawBgra, int width, int height)
    {
        // Simple BMP-style conversion for now
        // In production, use SkiaSharp or ImageSharp
        using var ms = new MemoryStream();
        
        // For simplicity, we'll just return the raw bytes
        // The Vision API can handle various formats
        // TODO: Proper PNG encoding with SkiaSharp
        return rawBgra;
    }

    private async Task<TextCheckResult> ProcessWithVisionApi(
        Stream imageStream,
        string[] searchTerms,
        CancellationToken cancellationToken)
    {
        using var ms = new MemoryStream();
        await imageStream.CopyToAsync(ms, cancellationToken);
        var imageBytes = ms.ToArray();
        
        var matches = await AnalyzeImageWithVision(imageBytes, searchTerms, cancellationToken);
        
        return new TextCheckResult(
            Found: matches.Any(m => m.Found),
            Matches: matches,
            PageCount: 1,
            ProcessedPages: 1,
            Method: "vision-ocr"
        );
    }

    private async Task<List<TermMatch>> AnalyzeImageWithVision(
        byte[] imageBytes,
        string[] searchTerms,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(_openAiApiKey))
        {
            throw new InvalidOperationException("OpenAI API key not configured");
        }

        var base64Image = Convert.ToBase64String(imageBytes);
        var termsJson = JsonSerializer.Serialize(searchTerms);
        
        var prompt = $@"Analyze this document image and search for these terms (case-insensitive): {string.Join(", ", searchTerms)}

For each term, indicate if it was found and provide a brief excerpt of the surrounding text (up to 50 characters on each side).

Respond ONLY with valid JSON in this exact format:
{{
  ""terms"": [
    {{ ""term"": ""example"", ""found"": true, ""contexts"": [""...surrounding text...""] }},
    {{ ""term"": ""other"", ""found"": false, ""contexts"": [] }}
  ]
}}";

        var requestBody = new
        {
            model = "gpt-4o",
            messages = new[]
            {
                new
                {
                    role = "user",
                    content = new object[]
                    {
                        new { type = "text", text = prompt },
                        new { 
                            type = "image_url", 
                            image_url = new { 
                                url = $"data:image/png;base64,{base64Image}",
                                detail = "high"
                            } 
                        }
                    }
                }
            },
            max_tokens = 1000
        };

        var request = new HttpRequestMessage(HttpMethod.Post, "https://api.openai.com/v1/chat/completions");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _openAiApiKey);
        request.Content = new StringContent(
            JsonSerializer.Serialize(requestBody),
            Encoding.UTF8,
            "application/json"
        );

        var response = await _httpClient.SendAsync(request, cancellationToken);
        var responseJson = await response.Content.ReadAsStringAsync(cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            _logger.LogError("OpenAI API error: {Response}", responseJson);
            throw new Exception($"OpenAI API error: {response.StatusCode}");
        }

        return ParseVisionResponse(responseJson, searchTerms);
    }

    private List<TermMatch> ParseVisionResponse(string responseJson, string[] searchTerms)
    {
        try
        {
            using var doc = JsonDocument.Parse(responseJson);
            var content = doc.RootElement
                .GetProperty("choices")[0]
                .GetProperty("message")
                .GetProperty("content")
                .GetString();

            // Extract JSON from the response (may be wrapped in markdown)
            var jsonMatch = Regex.Match(content ?? "", @"\{[\s\S]*\}");
            if (!jsonMatch.Success)
            {
                _logger.LogWarning("Could not parse Vision API response: {Content}", content);
                return searchTerms.Select(t => new TermMatch(t, false, new List<string>())).ToList();
            }

            using var resultDoc = JsonDocument.Parse(jsonMatch.Value);
            var terms = resultDoc.RootElement.GetProperty("terms");
            
            return terms.EnumerateArray().Select(t => new TermMatch(
                Term: t.GetProperty("term").GetString() ?? "",
                Found: t.GetProperty("found").GetBoolean(),
                Contexts: t.GetProperty("contexts").EnumerateArray()
                    .Select(c => c.GetString() ?? "")
                    .ToList()
            )).ToList();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to parse Vision API response");
            return searchTerms.Select(t => new TermMatch(t, false, new List<string>())).ToList();
        }
    }

    private static bool IsImage(string extension)
    {
        return extension is ".png" or ".jpg" or ".jpeg" or ".gif" or ".webp" or ".bmp";
    }
}
