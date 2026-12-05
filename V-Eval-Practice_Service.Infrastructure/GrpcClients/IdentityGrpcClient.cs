using System;
using System.Threading;
using System.Threading.Tasks;
using Grpc.Net.Client;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using VEval.Grpc.Identity;
using V_Eval_Practice_Service.Application.Common.Interfaces;

namespace V_Eval_Practice_Service.Infrastructure.GrpcClients;

public class IdentityGrpcClient : IIdentityGrpcClient
{
    private readonly string _serviceUrl;
    private readonly ILogger<IdentityGrpcClient> _logger;

    public IdentityGrpcClient(IConfiguration configuration, ILogger<IdentityGrpcClient> logger)
    {
        _serviceUrl = configuration["GrpcSettings:IdentityServiceUrl"] ?? "http://localhost:5155";
        _logger = logger;
    }

    public async Task<(bool Exists, string? CampusId, string? CampusName, int TargetScore)> GetStudentProfileAsync(
        Guid studentId,
        CancellationToken ct = default)
    {
        try
        {
            using var channel = GrpcChannel.ForAddress(_serviceUrl);
            var client = new IdentityGrpc.IdentityGrpcClient(channel);

            var request = new GetStudentSummaryRequest
            {
                StudentId = studentId.ToString()
            };

            var response = await client.GetStudentProfileSummaryAsync(request, cancellationToken: ct);
            return (response.Exists, response.CampusId, response.CampusName, response.TargetScore);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Lỗi khi gọi gRPC Identity Service ({ServiceUrl}) cho student {StudentId}",
                _serviceUrl, studentId);
            throw;
        }
    }

    public async Task<double> GetStudentWeeklyCommittedHoursAsync(
        Guid studentId,
        CancellationToken ct = default)
    {
        try
        {
            using var channel = GrpcChannel.ForAddress(_serviceUrl);
            var client = new IdentityGrpc.IdentityGrpcClient(channel);

            var response = await client.GetStudentProfileSummaryAsync(
                new GetStudentSummaryRequest { StudentId = studentId.ToString() },
                cancellationToken: ct);

            if (response.Exists && response.StudyHoursDay > 0)
            {
                return Math.Round(Math.Clamp(response.StudyHoursDay * 7.0, 3.5, 40.0), 1);
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Không thể đọc StudyHoursDay từ Identity gRPC cho {StudentId}, dùng định mức 10h/tuần", studentId);
        }

        return 10.0;
    }

    public async Task<System.Collections.Generic.List<(Guid StudentId, string Name, string Email, string CampusId, string SchoolName, int TargetScore)>> GetParentStudentsAsync(
        Guid parentId,
        CancellationToken ct = default)
    {
        try
        {
            using var channel = GrpcChannel.ForAddress(_serviceUrl);
            var client = new IdentityGrpc.IdentityGrpcClient(channel);

            var request = new GetParentStudentsRequest
            {
                ParentId = parentId.ToString()
            };

            var response = await client.GetParentStudentsAsync(request, cancellationToken: ct);
            var result = new System.Collections.Generic.List<(Guid StudentId, string Name, string Email, string CampusId, string SchoolName, int TargetScore)>();

            if (response?.Students != null)
            {
                foreach (var item in response.Students)
                {
                    if (Guid.TryParse(item.StudentId, out var sId))
                    {
                        result.Add((
                            sId,
                            item.Name,
                            item.Email,
                            item.CampusId,
                            !string.IsNullOrWhiteSpace(item.SchoolName) ? item.SchoolName : string.Empty,
                            item.TargetScore > 0 ? item.TargetScore : 0
                        ));
                    }
                }
            }

            return result;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "[Identity gRPC] Không thể lấy danh sách học sinh cho Phụ huynh {ParentId}.", parentId);
            return new System.Collections.Generic.List<(Guid StudentId, string Name, string Email, string CampusId, string SchoolName, int TargetScore)>();
        }
    }

    public async Task<(bool Exists, string FullName, string Phone, string Email, string Specialty)> GetTeacherProfileAsync(
        Guid teacherId,
        CancellationToken ct = default)
    {
        try
        {
            using var channel = GrpcChannel.ForAddress(_serviceUrl);
            var client = new IdentityGrpc.IdentityGrpcClient(channel);

            var request = new GetTeacherProfileRequest
            {
                TeacherId = teacherId.ToString()
            };

            var response = await client.GetTeacherProfileAsync(request, cancellationToken: ct);
            if (response != null && response.Exists)
            {
                return (true, response.FullName, response.Phone, response.Email, response.Specialty);
            }
            return (false, string.Empty, string.Empty, string.Empty, string.Empty);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "[Identity gRPC] Không thể lấy hồ sơ giáo viên cho TeacherId {TeacherId}.", teacherId);
            return (false, string.Empty, string.Empty, string.Empty, string.Empty);
        }
    }

    public async Task<System.Collections.Generic.Dictionary<Guid, string>> GetStudentNamesAsync(
        System.Collections.Generic.IEnumerable<Guid> studentIds,
        CancellationToken ct = default)
    {
        var result = new System.Collections.Generic.Dictionary<Guid, string>();
        var idList = System.Linq.Enumerable.ToList(System.Linq.Enumerable.Distinct(studentIds));
        if (!idList.Any()) return result;

        try
        {
            using var channel = GrpcChannel.ForAddress(_serviceUrl);
            var client = new IdentityGrpc.IdentityGrpcClient(channel);

            var req = new GetStudentsByIdsRequest();
            foreach (var sid in idList)
            {
                req.StudentIds.Add(sid.ToString());
            }

            var response = await client.GetStudentsByIdsAsync(req, cancellationToken: ct);
            if (response?.Students != null)
            {
                foreach (var s in response.Students)
                {
                    if (Guid.TryParse(s.StudentId, out var parsedGuid) && !string.IsNullOrWhiteSpace(s.Name))
                    {
                        result[parsedGuid] = s.Name;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "[Identity gRPC] Không thể lấy tên học sinh cho {Count} IDs từ {Url}.", idList.Count, _serviceUrl);
        }

        return result;
    }
}
