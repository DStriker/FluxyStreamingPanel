using Fluxy.API.Contracts.Common;
using Fluxy.API.Contracts.ResellerContent;
using Fluxy.API.Controllers.Support;
using Fluxy.API.Extensions;
using Fluxy.Core.Content.Enums;
using Fluxy.Core.Content.Interfaces;
using Fluxy.Core.Content.Models;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Fluxy.API.Controllers.Reseller
{
    /// <summary>
    /// The reseller's read-only view of the content categories.
    /// </summary>
    /// <remarks>
    /// The role-only gate and GET-only fence are the same as every other
    /// <c>reseller/*</c> controller. The list is not paged and the content type is mandatory;
    /// the admin reorder and category writes are absent here and answer
    /// <c>405 method_not_allowed</c>.
    /// </remarks>
    [ApiController]
    [Route("reseller/content-categories")]
    [Authorize(Policy = AuthenticationExtensions.ResellerPolicy)]
    [Produces("application/json")]
    public sealed class ResellerContentCategoriesController : ApiControllerBase
    {
        private readonly IContentCategoryService _categories;

        /// <summary>
        /// Initializes a new instance of the
        /// <see cref="ResellerContentCategoriesController"/> class.
        /// </summary>
        /// <param name="categories">Service that reads the categories.</param>
        /// <param name="antiforgery">Service that builds and checks the CSRF token.</param>
        /// <param name="logger">Logger the refusals worth remembering are reported to.</param>
        public ResellerContentCategoriesController(
            IContentCategoryService categories,
            IAntiforgery antiforgery,
            ILogger<ResellerContentCategoriesController> logger)
            : base(antiforgery, logger)
        {
            _categories = categories;
        }

        /// <summary>Reports every category of one kind of content, in position order.</summary>
        [HttpGet]
        [ProducesResponseType<ResellerContentCategoryListResponse>(StatusCodes.Status200OK)]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status400BadRequest)]
        public async Task<IActionResult> GetCategories(
            [FromQuery] string? type,
            CancellationToken cancellationToken)
        {
            NoStore();

            if (User.UserId() is null)
            {
                return ApiResults.Anonymous();
            }

            var wantedType = ContentTypeTextParser.ParseOrNull(type);

            if (wantedType is null)
            {
                return ApiResults.ValidationFailed(new Dictionary<string, string[]>(StringComparer.Ordinal)
                {
                    ["type"] = [ContentTypeTextParser.Hint]
                });
            }

            var items = await _categories.GetAllAsync(wantedType.Value, cancellationToken);

            return Ok(new ResellerContentCategoryListResponse
            {
                Items = items.Select(ToItem).ToList()
            });
        }

        /// <summary>Answers <c>405</c> to every collection method the resource does not own.</summary>
        /// <returns>405 <c>method_not_allowed</c>.</returns>
        [AcceptVerbs("POST", "PUT", "PATCH", "DELETE")]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status405MethodNotAllowed)]
        public IActionResult RejectMethod() => MethodNotAllowed();

        /// <summary>Answers <c>405</c> to every method on the reorder path.</summary>
        /// <returns>405 <c>method_not_allowed</c>.</returns>
        [AcceptVerbs("GET", "POST", "PUT", "PATCH", "DELETE", Route = "order")]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status405MethodNotAllowed)]
        public IActionResult RejectOrderMethod() => MethodNotAllowed();

        /// <summary>Answers <c>405</c> to every method on one category.</summary>
        /// <returns>405 <c>method_not_allowed</c>.</returns>
        [AcceptVerbs("GET", "POST", "PUT", "PATCH", "DELETE", Route = "{id:guid}")]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status405MethodNotAllowed)]
        public IActionResult RejectCategoryMethod() => MethodNotAllowed();

        private static IActionResult MethodNotAllowed()
            => new ObjectResult(new MessageResponse
            {
                Code = "method_not_allowed",
                Message = "The method is not allowed for this resource."
            })
            { StatusCode = StatusCodes.Status405MethodNotAllowed };

        private static ResellerContentCategoryItemResponse ToItem(ContentCategory item) => new()
        {
            Id = item.Id.ToString(),
            Name = item.Name,
            ContentType = item.Type.ToString(),
            SortOrder = item.SortOrder
        };
    }
}
