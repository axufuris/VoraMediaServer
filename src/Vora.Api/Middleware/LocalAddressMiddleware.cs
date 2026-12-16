using Vora.Api.Extensions;
using Vora.Application.Net;

namespace Vora.Api.Middleware;

public class LocalAddressMiddleware(RequestDelegate next, ILocalAddressBook addressBook)
{
    public Task InvokeAsync(HttpContext context)
    {
        addressBook.Record(context.Request.Scheme, context.Request.Host.Value ?? string.Empty, context.GetClientAddress());
        return next(context);
    }
}
