using System;
using System.Collections.Generic;
using MediatR;
using V_Eval_Practice_Service.Application.Common.Models;
using V_Eval_Practice_Service.Application.Features.Classes.DTOs;

namespace V_Eval_Practice_Service.Application.Features.Classes.Queries.GetStudentMicroWorksheets;

/// <summary>
/// Truy vấn danh sách phiếu bài tập vi mô mà giảng viên đã giao tới các nhóm của học sinh.
/// </summary>
public record GetStudentMicroWorksheetsQuery(Guid StudentId) : IRequest<Result<List<StudentMicroWorksheetDto>>>;

