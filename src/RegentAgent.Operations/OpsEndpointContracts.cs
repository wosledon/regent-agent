using RegentAgent.Contracts.Operations;

namespace RegentAgent.Operations;

internal static class OpsEndpointContracts
{
    public static RouteHandlerBuilder WithOpsErrors(this RouteHandlerBuilder builder,
        bool badRequest = false, bool notFound = false, bool conflict = false, bool precondition = false,
        bool unprocessableEntity = false)
    {
        builder.Produces<OpsErrorResponse>(StatusCodes.Status401Unauthorized)
            .Produces<OpsErrorResponse>(StatusCodes.Status403Forbidden);
        if (badRequest) builder.Produces<OpsErrorResponse>(StatusCodes.Status400BadRequest);
        if (notFound) builder.Produces<OpsErrorResponse>(StatusCodes.Status404NotFound);
        if (conflict) builder.Produces<OpsErrorResponse>(StatusCodes.Status409Conflict);
        if (precondition) builder.Produces<OpsErrorResponse>(StatusCodes.Status412PreconditionFailed);
        if (unprocessableEntity) builder.Produces<OpsErrorResponse>(StatusCodes.Status422UnprocessableEntity);
        return builder;
    }
}
