using System.ComponentModel.DataAnnotations;

namespace DotnetAPI.Models;

/// <summary>
/// Request body for creating or updating a category.
/// [ApiController] returns 400 ValidationProblemDetails automatically when validation fails.
/// </summary>
public class CategoryRequest
{
    public const string DefaultColor = "#6B7280";

    [Required(ErrorMessage = "Name is required.")]
    [StringLength(100, ErrorMessage = "Name must be 100 characters or fewer.")]
    public string? Name { get; set; }

    /// <summary>Comma-separated keywords. Defaults to empty when omitted.</summary>
    public string? Keywords { get; set; }

    /// <summary>Hex colour. Defaults to grey when omitted.</summary>
    public string? Color { get; set; }

    public Category ToCategory(int id = 0) => new()
    {
        Id = id,
        Name = Name!.Trim(),
        Keywords = Keywords?.Trim() ?? string.Empty,
        Color = string.IsNullOrWhiteSpace(Color) ? DefaultColor : Color.Trim()
    };
}
