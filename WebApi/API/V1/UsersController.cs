using MediatR;
using Microsoft.AspNetCore.Mvc;
using PropertyMaster.Application.Common.Users;
using PropertyMaster.Application.Common.Users.DTO;
using PropertyMaster.Application.Common.Users.GetUsersByProperty;
using PropertyMaster.Application.UserActivity.Attributes;

namespace PropertyMaster.WebApi.API.V1
{
    [ApiVersion("1.0")]
    [Route("api/v{v:apiVersion}/users")]
    [ApiController]
    public class UsersController : ControllerBase
    {
        private readonly IMediator _mediator;
        private readonly IPageAccessGuard _pageAccess;
        private readonly IUserPropertyScope _propertyScope;

        public UsersController(IMediator mediator, IPageAccessGuard pageAccess, IUserPropertyScope propertyScope)
        {
            _mediator = mediator;
            _pageAccess = pageAccess;
            _propertyScope = propertyScope;
        }

        /// <summary>
        /// Get all users (with their emails), for the Menu Access Mapping screen: only for users who may view that
        /// screen (system admins, or its menu permission), never the guest demo login.
        /// </summary>
        [HttpGet("getall")]
        public async Task<ActionResult<IEnumerable<GetUserDTO>>> GetAllUsers()
        {
            var access = await _pageAccess.ForAsync(User, this.ActingUserId(0), AppPages.MenuAccessMapping, HttpContext.RequestAborted);
            if (!access.CanView)
                return StatusCode(StatusCodes.Status403Forbidden, new { message = "You do not have access to the user list." });

            var query = new GetUsersQuery();
            var result = await _mediator.Send(query);
            return Ok(result);
        }

        /// <summary>
        /// Get active users who have access to the given property, for @mention autocomplete. Only for a property the
        /// signed-in user has access to themselves; the guest demo login gets an empty list.
        /// </summary>
        [HttpGet("by-property/{propertyId}")]
        public async Task<ActionResult<List<GetUserDTO>>> GetByProperty(int propertyId)
        {
            // The guest login is open to anyone, so it gets no names or emails of the people who have access to a property
            if (User.IsDemoGuest()) return Ok(new List<GetUserDTO>());

            var allowed = await _propertyScope.PropertyIdsAsync(User, this.ActingUserId(0), HttpContext.RequestAborted);
            if (!allowed.Contains(propertyId))
                return StatusCode(StatusCodes.Status403Forbidden, new { message = "You do not have access to this property." });

            var result = await _mediator.Send(new GetUsersByPropertyQuery { PropertyId = propertyId });
            return Ok(result);
        }
    }
}
