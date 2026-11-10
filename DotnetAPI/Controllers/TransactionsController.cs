using Microsoft.AspNetCore.Mvc;
using DotnetAPI.Repositories;

namespace DotnetAPI.Controllers;

[ApiController]
[Route("api/[controller]")]
public class TransactionsController : ControllerBase
{
    private readonly TransactionRepository _transactionRepository;
    private readonly CategoryRepository _categoryRepository;

    public TransactionsController(TransactionRepository transactionRepository, CategoryRepository categoryRepository)
    {
        _transactionRepository = transactionRepository;
        _categoryRepository = categoryRepository;
    }

    [HttpGet]
    public IActionResult GetAll()
    {
        var transactions = _transactionRepository.GetAll();
        return Ok(transactions);
    }

    [HttpPut("{id}/category")]
    public IActionResult UpdateCategory(int id, [FromBody] int? categoryId)
    {
        // The FK isn't enforced by SQLite here, so check the category exists ourselves.
        if (categoryId is not null && !_categoryRepository.Exists(categoryId.Value))
        {
            ModelState.AddModelError(nameof(categoryId), $"Category {categoryId} does not exist.");
            return ValidationProblem(ModelState);
        }

        return _transactionRepository.UpdateCategory(id, categoryId) ? NoContent() : NotFound();
    }

    [HttpPut("{id}/notes")]
    public IActionResult UpdateNotes(int id, [FromBody] string? notes)
    {
        return _transactionRepository.UpdateNotes(id, notes) ? NoContent() : NotFound();
    }

    [HttpDelete("{id}")]
    public IActionResult Delete(int id)
    {
        return _transactionRepository.Delete(id) ? NoContent() : NotFound();
    }
}
