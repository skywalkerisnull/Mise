using Google.Rpc;
using Grpc.Core;
using Status = Grpc.Core.Status;

namespace Mise.Server.Infrastructure;

internal static class RpcErrors
{
    /// <summary>INVALID_ARGUMENT carrying google.rpc.BadRequest field violations, so clients can show them per field.</summary>
    public static RpcException Invalid(Dictionary<string, string> errors)
    {
        var badRequest = new BadRequest();
        badRequest.FieldViolations.AddRange(errors.Select(e => new BadRequest.Types.FieldViolation { Field = e.Key, Description = e.Value }));
        var status = new Google.Rpc.Status
        {
            Code = (int)Code.InvalidArgument,
            Message = string.Join(" ", errors.Values),
            Details = { Google.Protobuf.WellKnownTypes.Any.Pack(badRequest) },
        };
        return status.ToRpcException();
    }

    public static RpcException Invalid(string field, string message) => Invalid(new() { [field] = message });

    public static RpcException NotFound(string what) => new(new Status(StatusCode.NotFound, $"{what} not found."));

    public static RpcException FailedPrecondition(string message) => new(new Status(StatusCode.FailedPrecondition, message));

    /// <summary>UNAVAILABLE: something Mise depends on isn't answering (transcoding renders 503).</summary>
    public static RpcException Unavailable(string message) => new(new Status(StatusCode.Unavailable, message));

    /// <summary>PERMISSION_DENIED: the caller may not do this (transcoding renders 403).</summary>
    public static RpcException PermissionDenied(string message) => new(new Status(StatusCode.PermissionDenied, message));
}
