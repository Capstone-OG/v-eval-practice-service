using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace V_Eval_Practice_Service.Application.Common.Interfaces;

public static class StudentAccessResolver
{
    public static async Task<(bool IsAuthorized, Guid TargetStudentId)> ResolveTargetStudentIdAsync(
        Guid callerUserId,
        bool isStudentOnly,
        bool isTeacherOnly,
        bool hasElevatedRole,
        bool isParent,
        Guid? explicitStudentId,
        IIdentityGrpcClient? identityGrpc,
        CancellationToken ct = default)
    {
        if (!explicitStudentId.HasValue || explicitStudentId.Value == Guid.Empty)
        {
            return (true, callerUserId);
        }

        if (callerUserId == Guid.Empty || callerUserId == explicitStudentId.Value)
        {
            return (true, explicitStudentId.Value);
        }

        if (hasElevatedRole || isTeacherOnly)
        {
            return (true, explicitStudentId.Value);
        }

        if (isStudentOnly)
        {
            return (false, Guid.Empty);
        }

        if (identityGrpc != null)
        {
            try
            {
                var linkedChildren = await identityGrpc.GetParentStudentsAsync(callerUserId, ct);
                if (linkedChildren != null && linkedChildren.Any(c => c.StudentId == explicitStudentId.Value))
                {
                    return (true, explicitStudentId.Value);
                }
            }
            catch
            {
                if (isParent)
                {
                    return (false, Guid.Empty);
                }
            }
        }

        return isParent ? (false, Guid.Empty) : (true, explicitStudentId.Value);
    }
}

