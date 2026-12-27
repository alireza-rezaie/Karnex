using Application.Contracts;
using Application.Dtos.ProjectManagement;
using Domain.Entities.ProjectManagement;
using Domain.Enums;
using Domain.Exceptions;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Application.Features.WorkItems;

public record GetWorkItemsQuery(int? ProjectId, int? SprintId, WorkItemStatus? Status, WorkItemPriority? Priority, string? AssigneeId, string? Search) : IRequest<IReadOnlyList<WorkItemDto>>;
public record GetMyWorkItemsQuery : IRequest<IReadOnlyList<WorkItemDto>>;
public record GetWorkItemByIdQuery(int Id) : IRequest<WorkItemDto>;
public record GetDashboardTaskStatsQuery(int? ProjectId) : IRequest<DashboardTaskStatsDto>;
public record CreateWorkItemCommand(int ProjectId, string Title, string? Description, WorkItemType Type, WorkItemPriority Priority, string? AssigneeId, string? ReporterId, int? SprintId, int? ParentId, int? StoryPoints, DateTime? DueDate, List<LabelDto>? Labels, int DurationMinutes = 0) : IRequest<WorkItemDto>;
public record UpdateWorkItemCommand(int Id, string Title, string? Description, WorkItemType Type, WorkItemPriority Priority, string? AssigneeId, int? SprintId, int? ParentId, int? StoryPoints, DateTime? DueDate, List<LabelDto>? Labels) : IRequest<WorkItemDto>;
public record ChangeWorkItemStatusCommand(int Id, WorkItemStatus Status) : IRequest<WorkItemDto>;
public record DeleteWorkItemCommand(int Id) : IRequest<bool>;
public record AddWorkItemCommentCommand(int Id, string AuthorId, string Content) : IRequest<bool>;
public record GetWorkItemCommentsQuery(int Id) : IRequest<IReadOnlyList<WorkItemCommentDto>>;
public record AddWorkItemAttachmentCommand(int Id, string FileName, string Base64Content, string? ContentType) : IRequest<bool>;

public class WorkItemHandler(IUnitOfWork unitOfWork, ICurrentUserService currentUserService, IFileStorageService fileStorageService) : IRequestHandler<GetWorkItemsQuery, IReadOnlyList<WorkItemDto>>, IRequestHandler<GetMyWorkItemsQuery, IReadOnlyList<WorkItemDto>>, IRequestHandler<GetWorkItemByIdQuery, WorkItemDto>, IRequestHandler<GetDashboardTaskStatsQuery, DashboardTaskStatsDto>, IRequestHandler<CreateWorkItemCommand, WorkItemDto>, IRequestHandler<UpdateWorkItemCommand, WorkItemDto>, IRequestHandler<ChangeWorkItemStatusCommand, WorkItemDto>, IRequestHandler<DeleteWorkItemCommand, bool>, IRequestHandler<AddWorkItemCommentCommand, bool>, IRequestHandler<GetWorkItemCommentsQuery, IReadOnlyList<WorkItemCommentDto>>, IRequestHandler<AddWorkItemAttachmentCommand, bool>
{
    private DbSet<WorkItem> Items => unitOfWork.dbContext.Set<WorkItem>();
    public async Task<IReadOnlyList<WorkItemDto>> Handle(GetWorkItemsQuery r, CancellationToken ct)
    {
        var query = Items.AsNoTracking().AsQueryable();
        if (r.ProjectId.HasValue) query = query.Where(x => x.ProjectId == r.ProjectId);
        if (r.SprintId.HasValue) query = query.Where(x => x.SprintId == r.SprintId);
        if (r.Status.HasValue) query = query.Where(x => x.Status == r.Status);
        if (r.Priority.HasValue) query = query.Where(x => x.Priority == r.Priority);
        if (!string.IsNullOrWhiteSpace(r.AssigneeId)) query = query.Where(x => x.AssigneeId == r.AssigneeId);
        if (!string.IsNullOrWhiteSpace(r.Search)) query = query.Where(x => x.Title.Contains(r.Search) || x.Key.Contains(r.Search));
        return (await Detail(query).OrderByDescending(x => x.Created).ToListAsync(ct)).Select(ToDto).ToList();
    }
    public async Task<IReadOnlyList<WorkItemDto>> Handle(GetMyWorkItemsQuery r, CancellationToken ct)
    {
        var userId = currentUserService.UserId;
        return (await Detail(Items.AsNoTracking().Where(x => x.AssigneeId == userId)).OrderByDescending(x => x.Created).ToListAsync(ct)).Select(ToDto).ToList();
    }
    public async Task<WorkItemDto> Handle(GetWorkItemByIdQuery r, CancellationToken ct) => ToDto(await Detail(Items).FirstOrDefaultAsync(x => x.Id == r.Id, ct) ?? throw new NotFoundEntityException());
    public async Task<DashboardTaskStatsDto> Handle(GetDashboardTaskStatsQuery r, CancellationToken ct)
    {
        var query = Items.AsNoTracking().Where(x => !r.ProjectId.HasValue || x.ProjectId == r.ProjectId); var now = DateTime.UtcNow;
        return new(await query.CountAsync(ct), await query.CountAsync(x => x.Status == WorkItemStatus.InProgress, ct), await query.CountAsync(x => x.Status == WorkItemStatus.Done, ct), await query.CountAsync(x => x.DueDate < now && x.Status != WorkItemStatus.Done, ct));
    }
    public async Task<WorkItemDto> Handle(CreateWorkItemCommand r, CancellationToken ct)
    {
        if (r.DurationMinutes <= 0) throw new BadRequestEntityException("مدت زمان تسک باید بیشتر از صفر دقیقه باشد.");
        var project = await unitOfWork.dbContext.Set<Project>().FirstOrDefaultAsync(x => x.Id == r.ProjectId, ct) ?? throw new BadRequestEntityException("پروژه انتخاب‌شده وجود ندارد.");
        if (r.SprintId.HasValue && !await unitOfWork.dbContext.Set<Sprint>().AnyAsync(x => x.Id == r.SprintId && x.ProjectId == r.ProjectId, ct)) throw new BadRequestEntityException("اسپرینت برای این پروژه معتبر نیست.");
        if (r.ParentId.HasValue && !await Items.AnyAsync(x => x.Id == r.ParentId && x.ProjectId == r.ProjectId, ct)) throw new BadRequestEntityException("تسک والد برای این پروژه معتبر نیست.");
        var number = await Items.IgnoreQueryFilters().CountAsync(x => x.ProjectId == r.ProjectId, ct) + 1;
        var item = new WorkItem { ProjectId = r.ProjectId, Key = $"{project.Key}-{number}", Title = r.Title.Trim(), Description = r.Description?.Trim() ?? string.Empty, Type = r.Type, Priority = r.Priority, AssigneeId = r.AssigneeId, ReporterId = r.ReporterId, SprintId = r.SprintId, ParentId = r.ParentId, StoryPoints = r.StoryPoints, DueDate = r.DueDate, DurationMinutes = r.DurationMinutes, Created = DateTime.UtcNow, CreatedBy = r.ReporterId ?? string.Empty, Labels = Labels(r.Labels) };
        await unitOfWork.Repository<WorkItem>().AddAsync(item, ct); await unitOfWork.Save(ct); return ToDto(item);
    }
    public async Task<WorkItemDto> Handle(UpdateWorkItemCommand r, CancellationToken ct)
    {
        var item = await Detail(Items).FirstOrDefaultAsync(x => x.Id == r.Id, ct) ?? throw new NotFoundEntityException();
        if (r.SprintId.HasValue && !await unitOfWork.dbContext.Set<Sprint>().AnyAsync(x => x.Id == r.SprintId && x.ProjectId == item.ProjectId, ct)) throw new BadRequestEntityException("اسپرینت نامعتبر است.");
        if (r.ParentId == r.Id) throw new BadRequestEntityException("تسک نمی‌تواند والد خودش باشد.");
        item.Title = r.Title.Trim(); item.Description = r.Description?.Trim() ?? string.Empty; item.Type = r.Type; item.Priority = r.Priority; item.AssigneeId = r.AssigneeId; item.SprintId = r.SprintId; item.ParentId = r.ParentId; item.StoryPoints = r.StoryPoints; item.DueDate = r.DueDate; item.lastModified = DateTime.UtcNow;
        unitOfWork.dbContext.Set<WorkItemLabel>().RemoveRange(item.Labels); item.Labels = Labels(r.Labels); await unitOfWork.Save(ct); return ToDto(item);
    }
    public async Task<WorkItemDto> Handle(ChangeWorkItemStatusCommand r, CancellationToken ct)
    {
        var item = await Detail(Items).FirstOrDefaultAsync(x => x.Id == r.Id, ct) ?? throw new NotFoundEntityException(); item.Status = r.Status; item.CompletedAt = r.Status == WorkItemStatus.Done ? DateTime.UtcNow : null; item.lastModified = DateTime.UtcNow; await unitOfWork.Save(ct); return ToDto(item);
    }
    public async Task<bool> Handle(DeleteWorkItemCommand r, CancellationToken ct) { var item = await Items.FirstOrDefaultAsync(x => x.Id == r.Id, ct) ?? throw new NotFoundEntityException(); item.IsDelete = true; item.lastModified = DateTime.UtcNow; await unitOfWork.Save(ct); return true; }
    public async Task<IReadOnlyList<WorkItemCommentDto>> Handle(GetWorkItemCommentsQuery r, CancellationToken ct)
    {
        if (!await Items.AnyAsync(x => x.Id == r.Id, ct)) throw new NotFoundEntityException();
        return await unitOfWork.dbContext.Set<WorkItemComment>()
            .AsNoTracking()
            .Where(x => x.WorkItemId == r.Id)
            .OrderBy(x => x.Created)
            .Select(x => new WorkItemCommentDto(x.Id, x.WorkItemId, x.AuthorId, x.Content, x.Created))
            .ToListAsync(ct);
    }
    public async Task<bool> Handle(AddWorkItemCommentCommand r, CancellationToken ct) { if (!await Items.AnyAsync(x => x.Id == r.Id, ct)) throw new NotFoundEntityException(); await unitOfWork.Repository<WorkItemComment>().AddAsync(new() { WorkItemId = r.Id, AuthorId = r.AuthorId, Content = r.Content.Trim(), CreatedBy = r.AuthorId }, ct); await unitOfWork.Save(ct); return true; }
    public async Task<bool> Handle(AddWorkItemAttachmentCommand r, CancellationToken ct)
    {
        if (!await Items.AnyAsync(x => x.Id == r.Id, ct)) throw new NotFoundEntityException();
        if (string.IsNullOrWhiteSpace(r.FileName)) throw new BadRequestEntityException("نام فایل الزامی است.");
        if (string.IsNullOrWhiteSpace(r.Base64Content)) throw new BadRequestEntityException("محتوای Base64 فایل الزامی است.");

        var base64 = r.Base64Content.Trim();
        var contentType = string.IsNullOrWhiteSpace(r.ContentType) ? "application/octet-stream" : r.ContentType.Trim();
        var commaIndex = base64.IndexOf(',');
        if (base64.StartsWith("data:", StringComparison.OrdinalIgnoreCase) && commaIndex >= 0)
        {
            var metadata = base64[..commaIndex];
            if (string.IsNullOrWhiteSpace(r.ContentType))
            {
                var separatorIndex = metadata.IndexOf(';');
                if (separatorIndex > 5) contentType = metadata[5..separatorIndex];
            }
            if (!metadata.EndsWith(";base64", StringComparison.OrdinalIgnoreCase))
                throw new BadRequestEntityException("فرمت Data URL معتبر نیست.");
            base64 = base64[(commaIndex + 1)..];
        }

        byte[] fileBytes;
        try { fileBytes = Convert.FromBase64String(base64); }
        catch (FormatException) { throw new BadRequestEntityException("محتوای Base64 فایل معتبر نیست."); }
        if (fileBytes.Length == 0) throw new BadRequestEntityException("فایل خالی قابل بارگذاری نیست.");
        const int maxFileSizeBytes = 10 * 1024 * 1024;
        if (fileBytes.Length > maxFileSizeBytes)
            throw new BadRequestEntityException("حداکثر حجم مجاز فایل ۱۰ مگابایت است.");

        var safeFileName = Path.GetFileName(r.FileName.Trim());
        if (string.IsNullOrWhiteSpace(safeFileName))
            throw new BadRequestEntityException("نام فایل معتبر نیست.");

        var fileUrl = await fileStorageService.SaveAsync(fileBytes, safeFileName, ct);
        try
        {
            await unitOfWork.Repository<WorkItemAttachment>().AddAsync(new()
            {
                WorkItemId = r.Id,
                FileName = safeFileName,
                FileUrl = fileUrl,
                ContentType = contentType,
                Size = fileBytes.LongLength
            }, ct);
            await unitOfWork.Save(ct);
        }
        catch
        {
            await fileStorageService.DeleteAsync(fileUrl, CancellationToken.None);
            throw;
        }

        return true;
    }
    private static IQueryable<WorkItem> Detail(IQueryable<WorkItem> query) => query.Include(x => x.Labels).Include(x => x.Comments).Include(x => x.Attachments).Include(x => x.Subtasks);
    private static List<WorkItemLabel> Labels(IEnumerable<LabelDto>? labels) => labels?.Where(x => !string.IsNullOrWhiteSpace(x.Name)).Select(x => new WorkItemLabel { Name = x.Name.Trim(), Color = string.IsNullOrWhiteSpace(x.Color) ? "#6b7280" : x.Color! }).ToList() ?? [];
    private static WorkItemDto ToDto(WorkItem x)
    {
        var elapsedMinutes = Math.Max(0, (int)Math.Floor((DateTime.UtcNow - DateTime.SpecifyKind(x.Created, DateTimeKind.Utc)).TotalMinutes));
        var remainingMinutes = Math.Max(0, x.DurationMinutes - elapsedMinutes);
        return new(x.Id, x.Key, x.Title, x.Description, x.Type.ToString().ToLowerInvariant(), x.Status.ToString().ToLowerInvariant(), x.Priority.ToString().ToLowerInvariant(), x.AssigneeId, x.ReporterId, x.ProjectId, x.SprintId, x.ParentId, x.Labels.Select(l => l.Name).ToList(), x.StoryPoints, x.DueDate, x.Created, x.lastModified, x.Comments.Count, x.Attachments.Count, x.Subtasks.Count, x.Subtasks.Count(s => s.Status == WorkItemStatus.Done), x.DurationMinutes, remainingMinutes);
    }
}
