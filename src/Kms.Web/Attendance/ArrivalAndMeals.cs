using Kms.Web.Data;
using Microsoft.EntityFrameworkCore;

namespace Kms.Web.Attendance;

public sealed record ClosedMealEntry(long StudentId, long AttendanceRecordId,
    AttendanceStatus StatusAtClosing, long? LeaveRequestId, bool MealsServed, bool IsRefundable);

public sealed record GuardianLeaveDay(DateOnly Day, bool SentAfterCutoff, string MealStatus);
public sealed record GuardianLeave(long Id, long StudentId, DateOnly StartsOn, DateOnly EndsOn,
    string Status, string? ReviewNotes, IReadOnlyList<GuardianLeaveDay> Days);

public sealed class ArrivalAndMeals(KmsDbContext db, AttendanceScope scope)
{
    public async Task<AttendanceRecord> CheckIn(long actor, long classroom, long student,
        decimal temperature, CancellationToken ct)
    {
        if (temperature is < 30 or > 45 || decimal.Round(temperature, 1) != temperature)
            throw new AttendanceFailure(400, "Thân nhiệt cần nằm trong 30–45°C và có tối đa một chữ số thập phân.");
        var now = scope.UtcNow;
        var day = AttendanceScope.LocalDate(now);
        await using var tx = await scope.LockClass(classroom, ct);
        await scope.RequireTeacher(actor, classroom, day, ct);
        if (!await scope.Placements(day).AnyAsync(x => x.StudentId == student && x.ClassroomId == classroom, ct))
            throw new AttendanceFailure(404, "Trẻ không có trong danh sách lớp hôm nay.");

        var record = await db.AttendanceRecords.SingleOrDefaultAsync(x => x.StudentId == student && x.SchoolDate == day, ct);
        if (record is { Status: AttendanceStatus.CheckedIn } && record.ClassroomId == classroom)
            return record;
        if (record is not null && (record.ClassroomId != classroom || record.Status != AttendanceStatus.Unexcused))
            throw new AttendanceFailure(409, "Trẻ đã được điểm danh ở lớp khác, đã nghỉ có phép hoặc đã được bàn giao.");
        if (await ApprovedLeaves(day).AnyAsync(x => x.StudentId == student, ct))
            throw new AttendanceFailure(409, "Trẻ có đơn nghỉ đã duyệt cho hôm nay.");
        if (record is null)
        {
            record = new AttendanceRecord { StudentId = student, ClassroomId = classroom, SchoolDate = day };
            db.AttendanceRecords.Add(record);
        }
        // Late arrivals update attendance while the closed meal record keeps its original values.
        record.Status = AttendanceStatus.CheckedIn;
        record.CheckedInAtUtc = now;
        record.CheckedInById = actor;
        record.TemperatureCelsius = temperature;
        await db.SaveChangesAsync(ct);
        scope.Audit(actor, "attendance.checkIn", "attendance", record.Id, "checkedIn", now);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return record;
    }

    public async Task<long> SubmitLeave(long actor, long student, DateOnly start, DateOnly end,
        string? reason, CancellationToken ct)
    {
        reason = AttendanceScope.Text(reason, 1000, "Lý do nghỉ");
        var now = scope.UtcNow;
        var today = AttendanceScope.LocalDate(now);
        if (start < today || end < start || end.DayNumber - start.DayNumber > 30)
            throw new AttendanceFailure(400, "Chọn đợt nghỉ từ hôm nay, tối đa 31 ngày.");
        await scope.RequireGuardian(actor, student, false, ct);
        var classroom = await scope.Placements(start).Where(x => x.StudentId == student &&
            (x.EndsOn == null || x.EndsOn >= end)).Select(x => (long?)x.ClassroomId).SingleOrDefaultAsync(ct)
            ?? throw new AttendanceFailure(409, "Trẻ cần thuộc cùng một lớp trong kỳ nghỉ.");
        await using var tx = await scope.LockClass(classroom, ct);
        if (await db.LeaveRequests.AnyAsync(x => x.StudentId == student && x.Status != LeaveStatus.Rejected &&
            x.StartsOn <= end && x.EndsOn >= start, ct))
            throw new AttendanceFailure(409, "Khoảng ngày trùng với đơn nghỉ đang chờ hoặc đã duyệt.");

        var leave = new LeaveRequest
        {
            StudentId = student, GuardianUserId = actor, StartsOn = start, EndsOn = end,
            Reason = reason, Status = LeaveStatus.Pending, SubmittedAtUtc = now
        };
        db.LeaveRequests.Add(leave);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return leave.Id;
    }

    public async Task ReviewLeave(long actor, long classroom, long leaveId, bool approve,
        string? notes, CancellationToken ct)
    {
        notes = approve ? null : AttendanceScope.Text(notes, 500, "Lý do từ chối");
        var now = scope.UtcNow;
        await using var tx = await scope.LockClass(classroom, ct);
        await scope.RequireTeacher(actor, classroom, AttendanceScope.LocalDate(now), ct);
        var leave = await db.LeaveRequests.SingleOrDefaultAsync(x => x.Id == leaveId, ct)
            ?? throw new AttendanceFailure(404, "Không tìm thấy đơn nghỉ.");
        if (!await scope.Placements(leave.StartsOn).AnyAsync(x =>
            x.StudentId == leave.StudentId && x.ClassroomId == classroom &&
            (x.EndsOn == null || x.EndsOn >= leave.EndsOn), ct))
            throw new AttendanceFailure(404, "Đơn nghỉ không thuộc lớp này.");
        if (leave.Status != LeaveStatus.Pending)
            throw new AttendanceFailure(409, "Đơn nghỉ đã được xử lý.");
        if (approve && await db.AttendanceRecords.AnyAsync(x => x.StudentId == leave.StudentId &&
            x.SchoolDate >= leave.StartsOn && x.SchoolDate <= leave.EndsOn &&
            (x.CheckedInAtUtc != null || x.CheckedOutAtUtc != null), ct))
            throw new AttendanceFailure(409, "Trẻ đã đi học trong khoảng ngày xin nghỉ.");

        leave.Status = approve ? LeaveStatus.Approved : LeaveStatus.Rejected;
        leave.ReviewedById = actor;
        leave.ReviewedAtUtc = now;
        leave.ReviewNotes = notes;
        scope.Audit(actor, "leave.review", "leave", leave.Id, leave.Status.ToString(), now);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task<IReadOnlyList<GuardianLeave>> GuardianLeaves(long guardian, CancellationToken ct)
    {
        var leaves = await db.LeaveRequests.AsNoTracking().Where(x => x.GuardianUserId == guardian &&
                db.GuardianStudents.Any(g => g.GuardianUserId == guardian && g.StudentId == x.StudentId))
            .OrderByDescending(x => x.Id).Take(15).ToListAsync(ct);
        if (leaves.Count == 0) return [];
        var students = leaves.Select(x => x.StudentId).Distinct().ToArray();
        var start = leaves.Min(x => x.StartsOn);
        var end = leaves.Max(x => x.EndsOn);
        var closed = await (from entry in db.MealRosterEntries.AsNoTracking()
                            join roster in db.MealRosters.AsNoTracking() on entry.MealRosterId equals roster.Id
                            where roster.ClosedAtUtc != null && roster.SchoolDate >= start && roster.SchoolDate <= end &&
                                  students.Contains(entry.StudentId)
                            orderby roster.ClosedAtUtc descending, roster.Id descending
                            select new { roster.SchoolDate, Entry = entry }).ToListAsync(ct);
        var byDay = closed.ToLookup(x => (x.Entry.StudentId, x.SchoolDate), x => x.Entry);
        return leaves.Select(leave =>
        {
            var days = new List<GuardianLeaveDay>();
            for (var index = leave.StartsOn.DayNumber; index <= leave.EndsOn.DayNumber; index++)
            {
                var day = DateOnly.FromDayNumber(index);
                var late = leave.SubmittedAtUtc >= AttendanceScope.MealCutoffUtc(day);
                var entries = byDay[(leave.StudentId, day)];
                var state = leave.Status switch
                {
                    LeaveStatus.Rejected => "Rejected",
                    _ when entries.Any() => entries.Any(x => x.LeaveRequestId == leave.Id && x.IsRefundable)
                        ? "Refundable" : "NotRefundable",
                    _ when late => "Late",
                    LeaveStatus.Pending => "PendingReview",
                    _ => "PendingClose"
                };
                days.Add(new GuardianLeaveDay(day, late, state));
            }
            return new GuardianLeave(leave.Id, leave.StudentId, leave.StartsOn, leave.EndsOn,
                leave.Status.ToString(), leave.ReviewNotes, days);
        }).ToList();
    }

    public async Task<object> PreviewMeals(long actor, long classroom, DateOnly day, CancellationToken ct)
    {
        await scope.RequireTeacher(actor, classroom, scope.Today, ct);
        var closed = await db.MealRosters.AsNoTracking().SingleOrDefaultAsync(x =>
            x.ClassroomId == classroom && x.SchoolDate == day && x.ClosedAtUtc != null, ct);
        if (closed is not null)
            return new { closed.Id, closed.ClosedAtUtc, Entries = await ReadClosedEntries(closed.Id, ct) };
        var candidates = await RosterCandidates(classroom, day, ct);
        return new { IsClosed = false, Entries = candidates };
    }

    public async Task<long> CloseMeals(long actor, long classroom, DateOnly day, CancellationToken ct)
    {
        var now = scope.UtcNow;
        var today = AttendanceScope.LocalDate(now);
        if (day > today || now < AttendanceScope.MealCutoffUtc(day))
            throw new AttendanceFailure(400, "Chỉ chốt suất ăn của ngày đã tới, từ 08:00 giờ Việt Nam.");
        await using var tx = await scope.LockClass(classroom, ct);
        await scope.RequireTeacher(actor, classroom, today, ct);
        await scope.RequireTeacher(actor, classroom, day, ct);
        var roster = await db.MealRosters.SingleOrDefaultAsync(x => x.ClassroomId == classroom && x.SchoolDate == day, ct);
        if (roster?.ClosedAtUtc is not null)
            return roster.Id;

        var candidates = await RosterCandidates(classroom, day, ct);
        if (candidates.Count == 0)
            throw new AttendanceFailure(409, "Không có trẻ trong lớp vào ngày báo ăn.");
        var records = await db.AttendanceRecords.Where(x => x.ClassroomId == classroom && x.SchoolDate == day)
            .ToDictionaryAsync(x => x.StudentId, ct);
        roster ??= new MealRoster { ClassroomId = classroom, SchoolDate = day };
        if (roster.Id == 0)
            db.MealRosters.Add(roster);
        else
            db.MealRosterEntries.RemoveRange(await db.MealRosterEntries.Where(x => x.MealRosterId == roster.Id).ToListAsync(ct));
        roster.ClosedById = actor;
        roster.ClosedAtUtc = now;
        foreach (var row in candidates.Where(x => !records.ContainsKey(x.StudentId)))
        {
            var attendance = new AttendanceRecord
            {
                StudentId = row.StudentId, ClassroomId = classroom, SchoolDate = day,
                Status = row.LeaveRequestId.HasValue ? AttendanceStatus.Excused : AttendanceStatus.Unexcused
            };
            records.Add(row.StudentId, attendance);
            db.AttendanceRecords.Add(attendance);
        }
        await db.SaveChangesAsync(ct);

        foreach (var row in candidates)
            db.MealRosterEntries.Add(new MealRosterEntry
            {
                MealRosterId = roster.Id, StudentId = row.StudentId,
                AttendanceRecordId = records[row.StudentId].Id, LeaveRequestId = row.LeaveRequestId,
                MealsServed = row.MealsServed, IsRefundable = row.IsRefundable
            });
        scope.Audit(actor, "meals.close", "mealRoster", roster.Id, "closed", now);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return roster.Id;
    }

    // Accounting consumes these rows from closed rosters; journal and settlement own their own screens.
    public async Task<IReadOnlyList<ClosedMealEntry>> ReadClosedEntries(long rosterId, CancellationToken ct) =>
        await (from entry in db.MealRosterEntries.AsNoTracking()
               join roster in db.MealRosters on entry.MealRosterId equals roster.Id
               join attendance in db.AttendanceRecords on entry.AttendanceRecordId equals (long?)attendance.Id
               where roster.Id == rosterId && roster.ClosedAtUtc != null
               orderby entry.StudentId
               select new ClosedMealEntry(entry.StudentId, attendance.Id,
                   entry.MealsServed ? AttendanceStatus.CheckedIn :
                   entry.LeaveRequestId != null ? AttendanceStatus.Excused : AttendanceStatus.Unexcused,
                   entry.LeaveRequestId, entry.MealsServed, entry.IsRefundable)).ToListAsync(ct);

    private IQueryable<LeaveRequest> ApprovedLeaves(DateOnly day) =>
        db.LeaveRequests.AsNoTracking().Where(x => x.Status == LeaveStatus.Approved &&
            x.StartsOn <= day && x.EndsOn >= day);

    private async Task<List<RosterCandidate>> RosterCandidates(long classroom, DateOnly day, CancellationToken ct)
    {
        var students = await scope.Placements(day).Where(x => x.ClassroomId == classroom)
            .Select(x => x.StudentId).Distinct().ToListAsync(ct);
        var records = await db.AttendanceRecords.AsNoTracking()
            .Where(x => x.SchoolDate == day && students.Contains(x.StudentId)).ToListAsync(ct);
        if (records.Any(x => x.ClassroomId != classroom))
            throw new AttendanceFailure(409, "Có trẻ đã được điểm danh ở lớp khác. Hãy kiểm tra phân lớp.");
        var byStudent = records.ToDictionary(x => x.StudentId);
        var leaves = (await ApprovedLeaves(day).Where(x => students.Contains(x.StudentId)).ToListAsync(ct))
            .ToDictionary(x => x.StudentId);
        return students.Order().Select(student =>
        {
            var served = byStudent.TryGetValue(student, out var record) && record.CheckedInAtUtc.HasValue;
            var leave = served ? null : leaves.GetValueOrDefault(student);
            return new RosterCandidate(student, leave?.Id, served,
                leave?.SubmittedAtUtc < AttendanceScope.MealCutoffUtc(day));
        }).ToList();
    }

    private sealed record RosterCandidate(long StudentId, long? LeaveRequestId, bool MealsServed, bool IsRefundable);
}
