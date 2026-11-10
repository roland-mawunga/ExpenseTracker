using Microsoft.AspNetCore.Mvc;
using DotnetAPI.Models;
using DotnetAPI.Repositories;

namespace DotnetAPI.Controllers;

[ApiController]
[Route("api/[controller]")]
public class CategoriesController : ControllerBase
{
    private readonly CategoryRepository _categoryRepository;

    public CategoriesController(CategoryRepository categoryRepository)
    {
        _categoryRepository = categoryRepository;
    }

    [HttpGet]
    public IActionResult GetAll()
    {
        return Ok(_categoryRepository.GetAll());
    }

    [HttpGet("{id}")]
    public IActionResult GetById(int id)
    {
        var category = _categoryRepository.GetById(id);
        return category is null ? NotFound() : Ok(category);
    }

    [HttpPost]
    public IActionResult Create(CategoryRequest request)
    {
        var category = request.ToCategory();
        category.Id = _categoryRepository.Create(category);
        return CreatedAtAction(nameof(GetById), new { id = category.Id }, category);
    }

    [HttpPut("{id}")]
    public IActionResult Update(int id, CategoryRequest request)
    {
        return _categoryRepository.Update(request.ToCategory(id)) ? NoContent() : NotFound();
    }

    [HttpDelete("{id}")]
    public IActionResult Delete(int id)
    {
        return _categoryRepository.Delete(id) ? NoContent() : NotFound();
    }
}
