using Microsoft.AspNetCore.Mvc;

namespace PropertyMaster.WebApi.API.V1
{
    public static class ControllerPropertyContextExtensions
    {
        /// <summary>
        /// The property selected in the app, from the X-Selected-Property header the Angular property-context
        /// interceptor adds to every request; null when there is none. The demo property's id is negative (-1). It is only the user's choice: handlers must
        /// still check that the user has access to it.
        /// </summary>
        public static int? SelectedPropertyId(this ControllerBase controller)
            => int.TryParse(controller.Request.Headers["X-Selected-Property"].ToString(), out var id) && id != 0 ? id : null;
    }
}
