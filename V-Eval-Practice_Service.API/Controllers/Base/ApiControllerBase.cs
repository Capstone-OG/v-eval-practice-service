using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using V_Eval_Practice_Service.Application.Common.Interfaces;
using V_Eval_Practice_Service.Application.Common.Models;

namespace V_Eval_Practice_Service.API.Controllers.Base;

[ApiController]
public abstract class ApiControllerBase : ControllerBase
{
    protected readonly record struct CallerContext(
        Guid UserId,
        bool IsStudentOnly,
        bool IsTeacherOnly,
        bool HasElevatedRole,
        bool IsParent = false,
        bool IsManagerOnly = false,
        bool IsDirectorOrAdmin = false);

    private ISender? _mediator;
    protected ISender Mediator => _mediator ??= HttpContext.RequestServices.GetRequiredService<ISender>();

    /// <summary>
    /// Trích xuất ngữ cảnh định danh và vai trò người gọi từ Gateway Headers (X-User-Id, X-User-Role) hoặc JWT Claims.
    /// </summary>
    protected CallerContext ResolveCallerContext(Guid? explicitUserId = null)
    {
        var userId = ResolveUserId(explicitUserId);
        var roles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (Request.Headers.TryGetValue("X-User-Role", out var roleHeader))
        {
            foreach (var raw in roleHeader)
            {
                if (string.IsNullOrWhiteSpace(raw)) continue;
                foreach (var token in raw.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    roles.Add(token.Trim());
                }
            }
        }

        if (User != null)
        {
            foreach (var claim in User.FindAll(ClaimTypes.Role).Concat(User.FindAll("role")))
            {
                if (!string.IsNullOrWhiteSpace(claim.Value))
                {
                    roles.Add(claim.Value.Trim());
                }
            }
        }

        bool isDirectorOrAdmin = roles.Contains("ADMINISTRATOR")
            || roles.Contains("ADMIN")
            || roles.Contains("ACADEMIC_DIRECTOR");
        bool isManager = roles.Contains("ACADEMIC_MANAGER") || roles.Contains("MANAGER");
        bool hasElevated = isDirectorOrAdmin || isManager;
        bool hasTeacher = roles.Contains("TEACHER") || roles.Contains("MENTOR");
        bool hasStudent = roles.Contains("STUDENT");
        bool hasParent = roles.Contains("PARENT");

        return new CallerContext(
            UserId: userId,
            IsStudentOnly: hasStudent && !hasTeacher && !hasElevated && !hasParent,
            IsTeacherOnly: hasTeacher && !hasElevated,
            HasElevatedRole: hasElevated,
            IsParent: hasParent,
            IsManagerOnly: isManager && !isDirectorOrAdmin,
            IsDirectorOrAdmin: isDirectorOrAdmin);
    }

    /// <summary>
    /// Phân giải StudentId mục tiêu khi phụ huynh/giảng viên/quản lý tra cứu hộ học sinh theo ?studentId=...
    /// Tự động xác thực quan hệ giám hộ Phụ huynh - Con qua IdentityGrpc khi vai trò là PARENT.
    /// </summary>
    protected Task<(bool IsAuthorized, Guid TargetStudentId)> ResolveTargetStudentIdAsync(
        Guid? explicitStudentId,
        CancellationToken ct = default)
    {
        var caller = ResolveCallerContext();
        var identityGrpc = HttpContext?.RequestServices.GetService<IIdentityGrpcClient>();
        return StudentAccessResolver.ResolveTargetStudentIdAsync(
            caller.UserId,
            caller.IsStudentOnly,
            caller.IsTeacherOnly,
            caller.HasElevatedRole,
            caller.IsParent,
            explicitStudentId,
            identityGrpc,
            ct);
    }

    /// <summary>
    /// Trích xuất định danh người dùng theo thứ tự ưu tiên:
    /// 1. Trusted Header 'X-User-Id' từ API Gateway YARP
    /// 2. JWT Bearer Claim ('sub' hoặc NameIdentifier) khi gọi trực tiếp có xác thực
    /// 3. Tham số tường minh từ Query/Body (nếu có)
    /// </summary>
    protected Guid ResolveUserId(Guid? explicitUserId = null)
    {
        if (Request.Headers.TryGetValue("X-User-Id", out var userIdHeader) &&
            Guid.TryParse(userIdHeader, out var gatewayUserId) &&
            gatewayUserId != Guid.Empty)
        {
            return gatewayUserId;
        }

        if (User?.Identity?.IsAuthenticated == true)
        {
            var claimVal = User.FindFirst("sub")?.Value ?? User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            if (!string.IsNullOrWhiteSpace(claimVal) &&
                Guid.TryParse(claimVal, out var jwtUserId) &&
                jwtUserId != Guid.Empty)
            {
                return jwtUserId;
            }
        }

        if (explicitUserId.HasValue && explicitUserId.Value != Guid.Empty)
        {
            return explicitUserId.Value;
        }

        return Guid.Empty;
    }

    protected IActionResult HandleResult<T>(Result<T> result)
    {
        if (result.IsSuccess)
        {
            return Ok(result.Value);
        }

        return MapError(result.Error, result.Errors);
    }

    protected IActionResult HandleResult(Result result)
    {
        if (result.IsSuccess)
        {
            return Ok();
        }

        return MapError(result.Error, result.Errors);
    }

    private IActionResult MapError(Error mainError, IReadOnlyList<Error> errors)
    {
        var response = errors.Count > 1
            ? (object)new { errors }
            : new { error = mainError };

        return mainError.Type switch
        {
            ErrorType.Validation => BadRequest(response),
            ErrorType.NotFound => NotFound(response),
            ErrorType.Conflict => Conflict(response),
            ErrorType.Unauthorized => Unauthorized(response),
            ErrorType.Forbidden => StatusCode(StatusCodes.Status403Forbidden, response),
            ErrorType.UnprocessableEntity => UnprocessableEntity(response),
            _ => BadRequest(response)
        };
    }
}
