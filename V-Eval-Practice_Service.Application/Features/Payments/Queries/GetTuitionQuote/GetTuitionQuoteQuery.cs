using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using MediatR;
using V_Eval_Practice_Service.Application.Common.Interfaces.Services;
using V_Eval_Practice_Service.Application.Common.Models;
using V_Eval_Practice_Service.Application.Features.Payments.DTOs;

namespace V_Eval_Practice_Service.Application.Features.Payments.Queries.GetTuitionQuote;

public record GetTuitionQuoteQuery(Guid StudentId, Guid CourseId) : IRequest<Result<TuitionQuoteResponseDto>>;

public class GetTuitionQuoteQueryHandler : IRequestHandler<GetTuitionQuoteQuery, Result<TuitionQuoteResponseDto>>
{
    private readonly ITuitionQuoteService _tuitionQuoteService;

    public GetTuitionQuoteQueryHandler(ITuitionQuoteService tuitionQuoteService)
    {
        _tuitionQuoteService = tuitionQuoteService;
    }

    public async Task<Result<TuitionQuoteResponseDto>> Handle(GetTuitionQuoteQuery request, CancellationToken cancellationToken)
    {
        if (request.StudentId == Guid.Empty || request.CourseId == Guid.Empty)
        {
            return Result<TuitionQuoteResponseDto>.Failure(
                Error.Validation("Quote.InvalidParams", "StudentId và CourseId không được để trống."));
        }

        var quote = await _tuitionQuoteService.CalculateQuoteAsync(request.StudentId, request.CourseId, cancellationToken);
        if (quote == null)
        {
            return Result<TuitionQuoteResponseDto>.Failure(
                Error.NotFound("Course.NotFound", $"Không tìm thấy khóa học {request.CourseId} hoặc khóa đã ngừng hoạt động."));
        }

        return Result<TuitionQuoteResponseDto>.Success(quote);
    }
}

public record GetCourseQuotesByStudentQuery(Guid StudentId, Guid? CampusId = null) : IRequest<Result<IReadOnlyList<TuitionQuoteResponseDto>>>;

public class GetCourseQuotesByStudentQueryHandler : IRequestHandler<GetCourseQuotesByStudentQuery, Result<IReadOnlyList<TuitionQuoteResponseDto>>>
{
    private readonly ITuitionQuoteService _tuitionQuoteService;

    public GetCourseQuotesByStudentQueryHandler(ITuitionQuoteService tuitionQuoteService)
    {
        _tuitionQuoteService = tuitionQuoteService;
    }

    public async Task<Result<IReadOnlyList<TuitionQuoteResponseDto>>> Handle(
        GetCourseQuotesByStudentQuery request,
        CancellationToken cancellationToken)
    {
        if (request.StudentId == Guid.Empty)
        {
            return Result<IReadOnlyList<TuitionQuoteResponseDto>>.Failure(
                Error.Validation("Quote.InvalidStudent", "StudentId không được để trống."));
        }

        var list = await _tuitionQuoteService.CalculateQuotesForStudentAsync(
            request.StudentId,
            request.CampusId,
            cancellationToken);
        return Result<IReadOnlyList<TuitionQuoteResponseDto>>.Success(list);
    }
}

