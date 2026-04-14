using API.Services;
using Microsoft.AspNetCore.Mvc;

namespace API.Controllers;

[ApiController]
[Route("api/rag")]
public sealed class RagController : ControllerBase
{
    private readonly RagRepository _repo;
    private readonly NotesIndexer _indexer;

    public RagController(RagRepository repo, NotesIndexer indexer)
    {
        _repo = repo;
        _indexer = indexer;
    }

    // Rebuild notes index after changing cleaning/chunking rules.
    [HttpPost("reindex-notes")]
    public async Task<IActionResult> ReindexNotes(CancellationToken ct)
    {
        await _repo.ClearSourceAsync("notes", ct);
        var count = await _indexer.IndexAllAsync(ct);
        return Ok(new { indexedDocuments = count });
    }
}

