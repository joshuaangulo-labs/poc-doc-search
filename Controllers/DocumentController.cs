using DocSearch.Services;
using Microsoft.AspNetCore.Mvc;

namespace DocSearch.Controllers;

[ApiController]
[Route("api/[controller]")]
public class DocumentController : ControllerBase
{
    private readonly DocumentSearchService _searchService;
    private readonly ILogger<DocumentController> _logger;

    public DocumentController(
        DocumentSearchService searchService,
        ILogger<DocumentController> logger)
    {
        _searchService = searchService;
        _logger = logger;
    }

    /// <summary>
    /// Check a document (PDF or image) for specific text terms
    /// </summary>
    /// <param name="file">PDF or image file to analyze</param>
    /// <param name="terms">Comma-separated list of terms to search for</param>
    /// <returns>Search results with matches and context</returns>
    [HttpPost("check")]
    [RequestSizeLimit(50_000_000)] // 50MB limit
    public async Task<IActionResult> CheckDocument(
        IFormFile file,
        [FromForm] string terms,
        CancellationToken cancellationToken)
    {
        if (file == null || file.Length == 0)
        {
            return BadRequest(new { error = "No file provided" });
        }

        if (string.IsNullOrWhiteSpace(terms))
        {
            return BadRequest(new { error = "No search terms provided" });
        }

        var searchTerms = terms
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToArray();

        if (searchTerms.Length == 0)
        {
            return BadRequest(new { error = "No valid search terms provided" });
        }

        _logger.LogInformation(
            "Checking document {FileName} ({Size} bytes) for terms: {Terms}",
            file.FileName,
            file.Length,
            string.Join(", ", searchTerms));

        try
        {
            using var stream = file.OpenReadStream();
            var result = await _searchService.CheckDocumentAsync(
                stream,
                file.FileName,
                searchTerms,
                cancellationToken);

            return Ok(result);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return StatusCode(500, new { error = ex.Message });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error processing document {FileName}", file.FileName);
            return StatusCode(500, new { error = "An error occurred processing the document" });
        }
    }

    /// <summary>
    /// Health check endpoint
    /// </summary>
    [HttpGet("health")]
    public IActionResult Health()
    {
        return Ok(new { status = "healthy", timestamp = DateTime.UtcNow });
    }
}
