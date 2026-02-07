# poc-doc-search

Document text search POC using OCR and GPT-4 Vision for PDF/image text extraction.

## Features

- **Text-based PDFs**: Direct text extraction (fast, free)
- **Scanned PDFs**: GPT-4 Vision OCR (accurate, paid)
- **Images**: GPT-4 Vision OCR (png, jpg, gif, webp, bmp)

## Smart Processing Flow

```
Upload file
    ↓
Is it an image? ──────────────────────────→ GPT-4 Vision
    ↓
Is it a PDF?
    ↓
Try to extract text directly (PdfPig)
    ↓
Got text? → Search locally (free, instant)
    ↓
No text (scanned)? → Render to images → GPT-4 Vision
```

## API

### POST /api/document/check

Check a document for specific text terms.

**Request:**
```bash
curl -X POST http://localhost:5000/api/document/check \
  -F "file=@document.pdf" \
  -F "terms=garnishment,wage order,court order"
```

**Response:**
```json
{
  "found": true,
  "matches": [
    {
      "term": "garnishment",
      "found": true,
      "contexts": [
        "...pursuant to the garnishment order dated..."
      ]
    },
    {
      "term": "wage order",
      "found": false,
      "contexts": []
    }
  ],
  "pageCount": 3,
  "processedPages": 3,
  "method": "text-extraction"
}
```

### GET /api/document/health

Health check endpoint.

## Configuration

Set the OpenAI API key in `appsettings.json` or via environment variable:

```json
{
  "OpenAI": {
    "ApiKey": "sk-..."
  }
}
```

Or:
```bash
export OpenAI__ApiKey="sk-..."
```

## Running

```bash
dotnet run
```

Then open http://localhost:5000/swagger for the API documentation.

## Cost Estimates

| Method | Cost |
|--------|------|
| Text extraction | Free |
| GPT-4 Vision (per page) | ~$0.01-0.03 |

Text-based PDFs are processed for free. Only scanned documents and images use the paid Vision API.

## Dependencies

- **PdfPig**: PDF text extraction
- **Docnet.Core**: PDF to image rendering
- **OpenAI GPT-4 Vision**: OCR for scanned documents

## Integration with TXI

To integrate with TXI, copy the `Services/DocumentSearchService.cs` to `TD.Core/Service/Document/` and register in DI.

```csharp
// In Startup.cs or Program.cs
services.AddHttpClient<DocumentSearchService>();
```

Then inject `DocumentSearchService` into your controller or service.
