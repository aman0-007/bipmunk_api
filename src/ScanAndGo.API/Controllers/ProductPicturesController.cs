using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ScanAndGo.Application.Pictures;

namespace ScanAndGo.API.Controllers;

[ApiController]
[Route("api/v1/product-pictures")]
[AllowAnonymous]
public sealed class ProductPicturesController : ControllerBase
{
    /// <summary>
    /// A drawing for a product as an SVG, made from its name and category. The same words always give the same
    /// drawing, so it can be used as the address of an image without signing in.
    /// </summary>
    [HttpGet]
    [ResponseCache(Duration = 7 * 24 * 60 * 60)]
    [Produces("image/svg+xml", "application/problem+json")]
    [ProducesResponseType<string>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    public ContentResult GetProductPicture(
        [FromQuery, MaxLength(255)] string name = "",
        [FromQuery, MaxLength(100)] string category = "") =>
        Content(ProductPicture.Draw(name, category), "image/svg+xml; charset=utf-8");
}
