using System;
using System.Collections.Generic;
using MediatR;
using V_Eval_Practice_Service.Application.Common.Models;
using V_Eval_Practice_Service.Application.Features.Classes.DTOs;

namespace V_Eval_Practice_Service.Application.Features.Classes.Queries.GetRemedialSessions;

public record GetTeacherRemedialSessionsQuery(
    Guid TeacherId,
    Guid? ClassId = null
) : IRequest<Result<List<ClassMicroRemedialSessionDto>>>;

public record GetStudentRemedialSessionsQuery(
    Guid StudentId
) : IRequest<Result<List<ClassMicroRemedialSessionDto>>>;

