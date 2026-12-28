using System.Linq.Expressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Kms.Web.Data;

public sealed class KmsDbContext(DbContextOptions<KmsDbContext> options)
    : IdentityDbContext<KmsUser, IdentityRole<long>, long>(options)
{
    public DbSet<StoredFile> StoredFiles => Set<StoredFile>();
    public DbSet<SchoolYear> SchoolYears => Set<SchoolYear>();
    public DbSet<AgeGroup> AgeGroups => Set<AgeGroup>();
    public DbSet<Classroom> Classrooms => Set<Classroom>();
    public DbSet<ClassAssignment> ClassAssignments => Set<ClassAssignment>();
    public DbSet<EnrollmentApplication> EnrollmentApplications => Set<EnrollmentApplication>();
    public DbSet<Student> Students => Set<Student>();
    public DbSet<GuardianStudent> GuardianStudents => Set<GuardianStudent>();
    public DbSet<StudentPlacement> StudentPlacements => Set<StudentPlacement>();
    public DbSet<AttendanceRecord> AttendanceRecords => Set<AttendanceRecord>();
    public DbSet<PickupSession> PickupSessions => Set<PickupSession>();
    public DbSet<PickupDelegation> PickupDelegations => Set<PickupDelegation>();
    public DbSet<PickupRequest> PickupRequests => Set<PickupRequest>();
    public DbSet<PickupHandover> PickupHandovers => Set<PickupHandover>();
    public DbSet<SecurityAlert> SecurityAlerts => Set<SecurityAlert>();
    public DbSet<LeaveRequest> LeaveRequests => Set<LeaveRequest>();
    public DbSet<MealRoster> MealRosters => Set<MealRoster>();
    public DbSet<MealRosterEntry> MealRosterEntries => Set<MealRosterEntry>();
    public DbSet<CameraDevice> CameraDevices => Set<CameraDevice>();
    public DbSet<CameraRequest> CameraRequests => Set<CameraRequest>();
    public DbSet<CameraEvidence> CameraEvidence => Set<CameraEvidence>();
    public DbSet<CameraExportJob> CameraExportJobs => Set<CameraExportJob>();
    public DbSet<ViewingAppointment> ViewingAppointments => Set<ViewingAppointment>();
    public DbSet<IncidentMinutes> IncidentMinutes => Set<IncidentMinutes>();
    public DbSet<FeeSchedule> FeeSchedules => Set<FeeSchedule>();
    public DbSet<FeeInvoice> FeeInvoices => Set<FeeInvoice>();
    public DbSet<InvoiceLine> InvoiceLines => Set<InvoiceLine>();
    public DbSet<Payment> Payments => Set<Payment>();
    public DbSet<Receipt> Receipts => Set<Receipt>();
    public DbSet<HealthRecord> HealthRecords => Set<HealthRecord>();
    public DbSet<StudentAllergy> StudentAllergies => Set<StudentAllergy>();
    public DbSet<VaccinationRecord> VaccinationRecords => Set<VaccinationRecord>();
    public DbSet<GrowthRecord> GrowthRecords => Set<GrowthRecord>();
    public DbSet<GrowthReference> GrowthReferences => Set<GrowthReference>();
    public DbSet<GrowthAssessment> GrowthAssessments => Set<GrowthAssessment>();
    public DbSet<Ingredient> Ingredients => Set<Ingredient>();
    public DbSet<IngredientMovement> IngredientMovements => Set<IngredientMovement>();
    public DbSet<WeeklyMenu> WeeklyMenus => Set<WeeklyMenu>();
    public DbSet<NutritionTarget> NutritionTargets => Set<NutritionTarget>();
    public DbSet<MenuPortion> MenuPortions => Set<MenuPortion>();
    public DbSet<MenuPortionIngredient> MenuPortionIngredients => Set<MenuPortionIngredient>();
    public DbSet<MenuStudentSubstitution> MenuStudentSubstitutions => Set<MenuStudentSubstitution>();
    public DbSet<DailyJournal> DailyJournals => Set<DailyJournal>();
    public DbSet<JournalPushDevice> JournalPushDevices => Set<JournalPushDevice>();
    public DbSet<JournalPushDelivery> JournalPushDeliveries => Set<JournalPushDelivery>();
    public DbSet<JournalAttachment> JournalAttachments => Set<JournalAttachment>();
    public DbSet<Message> Messages => Set<Message>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<AuditEvent> AuditEvents => Set<AuditEvent>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configuration)
    {
        // Connector/NET materializes MySQL DATE as DateTime. Keep date-only semantics in C#.
        configuration.Properties<DateOnly>().HaveConversion<MySqlDateOnlyConverter>().HaveColumnType("date");
    }

    protected override void OnModelCreating(ModelBuilder model)
    {
        base.OnModelCreating(model);
        ConfigureSchool(model);
        ConfigureAttendance(model);
        ConfigureCamera(model);
        ConfigureBilling(model);
        ConfigureCare(model);
        ConfigureCommunication(model);
    }

    private static void ConfigureSchool(ModelBuilder model)
    {
        model.Entity<KmsUser>().ToTable("users");
        model.Entity<IdentityRole<long>>().ToTable("roles");
        model.Entity<IdentityUserRole<long>>().ToTable("user_roles");
        model.Entity<IdentityUserClaim<long>>().ToTable("user_claims");
        model.Entity<IdentityRoleClaim<long>>().ToTable("role_claims");
        model.Entity<IdentityUserLogin<long>>().ToTable("user_logins");
        model.Entity<IdentityUserToken<long>>().ToTable("user_tokens");

        var file = model.Entity<StoredFile>().ToTable("stored_files");
        file.HasIndex(x => x.StorageKey).IsUnique();
        Link<StoredFile, KmsUser>(file, x => x.UploadedById);

        var year = model.Entity<SchoolYear>().ToTable("school_years", table =>
            table.HasCheckConstraint("ck_school_year_dates", "EndsOn >= StartsOn"));
        year.HasIndex(x => x.Code).IsUnique();

        var group = model.Entity<AgeGroup>().ToTable("age_groups", table =>
        {
            table.HasCheckConstraint("ck_age_groups_months",
                "MinimumCompletedMonths >= 0 AND MaximumCompletedMonths >= MinimumCompletedMonths");
            table.HasCheckConstraint("ck_age_groups_capacity", "CapacityLimit > 0");
        });
        group.HasIndex(x => x.Code).IsUnique();

        var classroom = model.Entity<Classroom>().ToTable("classrooms", table =>
            table.HasCheckConstraint("ck_classrooms_capacity", "Capacity > 0"));
        classroom.HasIndex(x => new { x.SchoolYearId, x.Code }).IsUnique();
        Link<Classroom, SchoolYear>(classroom, x => x.SchoolYearId);
        Link<Classroom, AgeGroup>(classroom, x => x.AgeGroupId);

        var assignment = model.Entity<ClassAssignment>().ToTable("class_assignments", table =>
            table.HasCheckConstraint("ck_class_assignment_dates", "EndsOn IS NULL OR EndsOn >= StartsOn"));
        assignment.HasKey(x => new { x.ClassroomId, x.StaffUserId, x.StartsOn });
        assignment.Property(x => x.Role).HasConversion<string>().HasMaxLength(24);
        Link<ClassAssignment, Classroom>(assignment, x => x.ClassroomId);
        Link<ClassAssignment, KmsUser>(assignment, x => x.StaffUserId);

        var enrollment = model.Entity<EnrollmentApplication>().ToTable("enrollment_applications");
        enrollment.HasIndex(x => new { x.SchoolYearId, x.Status, x.SubmittedAtUtc });
        enrollment.Property(x => x.Status).HasConversion<string>().HasMaxLength(24);
        enrollment.Property(x => x.Channel).HasConversion<string>().HasMaxLength(24);
        Link<EnrollmentApplication, SchoolYear>(enrollment, x => x.SchoolYearId);
        Link<EnrollmentApplication, KmsUser>(enrollment, x => x.SubmittedById);
        Link<EnrollmentApplication, KmsUser>(enrollment, x => x.GuardianUserId);
        Link<EnrollmentApplication, KmsUser>(enrollment, x => x.ReviewedById);
        Link<EnrollmentApplication, StoredFile>(enrollment, x => x.BirthCertificateFileId);

        var student = model.Entity<Student>().ToTable("students");
        student.HasIndex(x => x.Code).IsUnique();
        student.HasIndex(x => x.EnrollmentApplicationId).IsUnique();
        Link<Student, EnrollmentApplication>(student, x => x.EnrollmentApplicationId);

        var guardian = model.Entity<GuardianStudent>().ToTable("guardian_students");
        guardian.HasKey(x => new { x.StudentId, x.GuardianUserId });
        Link<GuardianStudent, Student>(guardian, x => x.StudentId);
        Link<GuardianStudent, KmsUser>(guardian, x => x.GuardianUserId);

        var placement = model.Entity<StudentPlacement>().ToTable("student_placements", table =>
            table.HasCheckConstraint("ck_student_placement_dates", "EndsOn IS NULL OR EndsOn >= StartsOn"));
        placement.HasIndex(x => new { x.StudentId, x.StartsOn }).IsUnique();
        placement.HasIndex(x => new { x.ClassroomId, x.StartsOn, x.EndsOn });
        Link<StudentPlacement, Student>(placement, x => x.StudentId);
        Link<StudentPlacement, Classroom>(placement, x => x.ClassroomId);
        Link<StudentPlacement, KmsUser>(placement, x => x.ApprovedById);
    }

    private static void ConfigureAttendance(ModelBuilder model)
    {
        var attendance = model.Entity<AttendanceRecord>().ToTable("attendance_records");
        attendance.HasIndex(x => new { x.StudentId, x.SchoolDate }).IsUnique();
        attendance.HasIndex(x => new { x.ClassroomId, x.SchoolDate, x.Status });
        attendance.Property(x => x.Status).HasConversion<string>().HasMaxLength(24);
        Link<AttendanceRecord, Student>(attendance, x => x.StudentId);
        Link<AttendanceRecord, Classroom>(attendance, x => x.ClassroomId);
        Link<AttendanceRecord, KmsUser>(attendance, x => x.CheckedInById);

        var session = model.Entity<PickupSession>().ToTable("pickup_sessions", table =>
            table.HasCheckConstraint("ck_pickup_session_window", "ExpiresAtUtc > OpenedAtUtc"));
        session.HasIndex(x => x.TokenHash).IsUnique();
        session.HasIndex(x => new { x.ClassroomId, x.SchoolDate });
        Link<PickupSession, Classroom>(session, x => x.ClassroomId);
        Link<PickupSession, KmsUser>(session, x => x.OpenedById);

        var delegation = model.Entity<PickupDelegation>().ToTable("pickup_delegations", table =>
            table.HasCheckConstraint("ck_pickup_delegation_window", "ValidUntilUtc > ValidFromUtc"));
        delegation.HasIndex(x => new { x.StudentId, x.ValidFromUtc, x.ValidUntilUtc });
        Link<PickupDelegation, GuardianStudent>(delegation, x => new { x.StudentId, x.GuardianUserId });
        Link<PickupDelegation, KmsUser>(delegation, x => x.DelegateUserId);
        Link<PickupDelegation, StoredFile>(delegation, x => x.PhotoFileId);

        var request = model.Entity<PickupRequest>().ToTable("pickup_requests");
        request.HasAlternateKey(x => new { x.Id, x.AttendanceRecordId }).HasName("ak_pickup_request_attendance");
        request.HasIndex(x => new { x.PickupSessionId, x.Status });
        request.Property(x => x.Status).HasConversion<string>().HasMaxLength(24);
        Link<PickupRequest, AttendanceRecord>(request, x => x.AttendanceRecordId);
        Link<PickupRequest, PickupSession>(request, x => x.PickupSessionId);
        Link<PickupRequest, PickupDelegation>(request, x => x.PickupDelegationId);
        Link<PickupRequest, KmsUser>(request, x => x.RequestedById);
        Link<PickupRequest, KmsUser>(request, x => x.ReviewedById);

        var handover = model.Entity<PickupHandover>().ToTable("pickup_handovers");
        handover.HasKey(x => x.AttendanceRecordId);
        handover.HasOne<PickupRequest>().WithMany()
            .HasForeignKey(x => new { x.PickupRequestId, x.AttendanceRecordId })
            .HasPrincipalKey(x => new { x.Id, x.AttendanceRecordId })
            .OnDelete(DeleteBehavior.Restrict);
        Link<PickupHandover, AttendanceRecord>(handover, x => x.AttendanceRecordId);
        Link<PickupHandover, KmsUser>(handover, x => x.ConfirmedById);

        var alert = model.Entity<SecurityAlert>().ToTable("security_alerts");
        alert.HasIndex(x => new { x.ClassroomId, x.RaisedAtUtc });
        Link<SecurityAlert, Classroom>(alert, x => x.ClassroomId);
        Link<SecurityAlert, PickupRequest>(alert, x => x.PickupRequestId);
        Link<SecurityAlert, KmsUser>(alert, x => x.RaisedById);

        var leave = model.Entity<LeaveRequest>().ToTable("leave_requests", table =>
            table.HasCheckConstraint("ck_leave_dates", "EndsOn >= StartsOn"));
        leave.HasIndex(x => new { x.StudentId, x.StartsOn, x.EndsOn });
        leave.Property(x => x.Status).HasConversion<string>().HasMaxLength(24);
        Link<LeaveRequest, GuardianStudent>(leave, x => new { x.StudentId, x.GuardianUserId });
        Link<LeaveRequest, KmsUser>(leave, x => x.ReviewedById);

        var roster = model.Entity<MealRoster>().ToTable("meal_rosters");
        roster.HasIndex(x => new { x.ClassroomId, x.SchoolDate }).IsUnique();
        Link<MealRoster, Classroom>(roster, x => x.ClassroomId);
        Link<MealRoster, KmsUser>(roster, x => x.ClosedById);

        var entry = model.Entity<MealRosterEntry>().ToTable("meal_roster_entries");
        entry.HasKey(x => new { x.MealRosterId, x.StudentId });
        Link<MealRosterEntry, MealRoster>(entry, x => x.MealRosterId);
        Link<MealRosterEntry, Student>(entry, x => x.StudentId);
        Link<MealRosterEntry, AttendanceRecord>(entry, x => x.AttendanceRecordId);
        Link<MealRosterEntry, LeaveRequest>(entry, x => x.LeaveRequestId);
    }

    private static void ConfigureCamera(ModelBuilder model)
    {
        var device = model.Entity<CameraDevice>().ToTable("camera_devices");
        device.HasIndex(x => new { x.RecorderKey, x.ChannelKey }).IsUnique();
        Link<CameraDevice, Classroom>(device, x => x.ClassroomId);

        var request = model.Entity<CameraRequest>().ToTable("camera_requests", table =>
            table.HasCheckConstraint("ck_camera_request_interval",
                "IncidentEndsAtUtc > IncidentStartsAtUtc AND IncidentEndsAtUtc <= DATE_ADD(IncidentStartsAtUtc, INTERVAL 60 MINUTE)"));
        request.HasIndex(x => x.Code).IsUnique();
        request.HasIndex(x => new { x.Status, x.RequestedAtUtc });
        request.Property(x => x.Status).HasConversion<string>().HasMaxLength(24);
        Link<CameraRequest, Student>(request, x => x.StudentId);
        Link<CameraRequest, CameraDevice>(request, x => x.CameraDeviceId);
        Link<CameraRequest, KmsUser>(request, x => x.RequestedById);
        Link<CameraRequest, KmsUser>(request, x => x.ReviewedById);

        var evidence = model.Entity<CameraEvidence>().ToTable("camera_evidence");
        evidence.HasKey(x => new { x.CameraRequestId, x.StoredFileId });
        Link<CameraEvidence, CameraRequest>(evidence, x => x.CameraRequestId);
        Link<CameraEvidence, StoredFile>(evidence, x => x.StoredFileId);

        var export = model.Entity<CameraExportJob>().ToTable("camera_export_jobs");
        export.HasIndex(x => x.CameraRequestId).IsUnique();
        export.HasIndex(x => new { x.Status, x.EnqueuedAtUtc });
        export.Property(x => x.Status).HasConversion<string>().HasMaxLength(24);
        Link<CameraExportJob, CameraRequest>(export, x => x.CameraRequestId);
        Link<CameraExportJob, StoredFile>(export, x => x.OutputFileId);

        var appointment = model.Entity<ViewingAppointment>().ToTable("viewing_appointments");
        appointment.HasIndex(x => new { x.CameraRequestId, x.StartsAtUtc });
        Link<ViewingAppointment, CameraRequest>(appointment, x => x.CameraRequestId);
        Link<ViewingAppointment, KmsUser>(appointment, x => x.ScheduledById);

        var minutes = model.Entity<IncidentMinutes>().ToTable("incident_minutes");
        minutes.HasKey(x => x.CameraRequestId);
        Link<IncidentMinutes, CameraRequest>(minutes, x => x.CameraRequestId);
        Link<IncidentMinutes, KmsUser>(minutes, x => x.RecordedById);
        Link<IncidentMinutes, StoredFile>(minutes, x => x.SignedDocumentFileId);
    }

    private static void ConfigureBilling(ModelBuilder model)
    {
        var schedule = model.Entity<FeeSchedule>().ToTable("fee_schedules", table =>
            table.HasCheckConstraint("ck_fee_schedule_amounts", "TuitionAmount >= 0 AND DailyMealAmount >= 0"));
        schedule.HasIndex(x => new { x.AgeGroupId, x.EffectiveFromMonth }).IsUnique();
        Link<FeeSchedule, AgeGroup>(schedule, x => x.AgeGroupId);

        var invoice = model.Entity<FeeInvoice>().ToTable("fee_invoices", table =>
            table.HasCheckConstraint("ck_fee_invoice_month", "DAYOFMONTH(BillingMonth) = 1"));
        invoice.HasIndex(x => x.Code).IsUnique();
        invoice.HasIndex(x => new { x.StudentId, x.BillingMonth }).IsUnique();
        invoice.HasIndex(x => new { x.BillingMonth, x.ClassroomId, x.Status });
        invoice.Property(x => x.Status).HasConversion<string>().HasMaxLength(24);
        Link<FeeInvoice, Student>(invoice, x => x.StudentId);
        Link<FeeInvoice, Classroom>(invoice, x => x.ClassroomId);
        Link<FeeInvoice, FeeSchedule>(invoice, x => x.FeeScheduleId);
        Link<FeeInvoice, KmsUser>(invoice, x => x.IssuedById);

        var line = model.Entity<InvoiceLine>().ToTable("invoice_lines", table =>
            table.HasCheckConstraint("ck_invoice_line_source",
                "Quantity > 0 AND ((Kind = 'MealRefund' AND RefundMealRosterId IS NOT NULL AND RefundStudentId IS NOT NULL AND UnitAmount <= 0) OR " +
                "(Kind <> 'MealRefund' AND RefundMealRosterId IS NULL AND RefundStudentId IS NULL AND UnitAmount >= 0))"));
        line.HasIndex(x => new { x.RefundMealRosterId, x.RefundStudentId }).IsUnique();
        line.Property(x => x.Kind).HasConversion<string>().HasMaxLength(24);
        Link<InvoiceLine, FeeInvoice>(line, x => x.FeeInvoiceId);
        Link<InvoiceLine, MealRosterEntry>(line, x => new { x.RefundMealRosterId, x.RefundStudentId });

        var payment = model.Entity<Payment>().ToTable("payments", table =>
            table.HasCheckConstraint("ck_payment_amount", "Amount > 0"));
        payment.HasIndex(x => x.BankReference).IsUnique();
        payment.Property(x => x.Method).HasConversion<string>().HasMaxLength(24);
        Link<Payment, FeeInvoice>(payment, x => x.FeeInvoiceId);
        Link<Payment, KmsUser>(payment, x => x.ConfirmedById);

        var receipt = model.Entity<Receipt>().ToTable("receipts");
        receipt.HasIndex(x => x.PaymentId).IsUnique();
        receipt.HasIndex(x => x.Code).IsUnique();
        Link<Receipt, Payment>(receipt, x => x.PaymentId);
    }

    private static void ConfigureCare(ModelBuilder model)
    {
        var health = model.Entity<HealthRecord>().ToTable("health_records");
        health.HasIndex(x => new { x.StudentId, x.ExaminedOn });
        Link<HealthRecord, Student>(health, x => x.StudentId);
        Link<HealthRecord, KmsUser>(health, x => x.RecordedById);

        var allergy = model.Entity<StudentAllergy>().ToTable("student_allergies");
        allergy.HasIndex(x => new { x.StudentId, x.Allergen }).IsUnique();
        Link<StudentAllergy, Student>(allergy, x => x.StudentId);
        Link<StudentAllergy, KmsUser>(allergy, x => x.RecordedById);

        var vaccination = model.Entity<VaccinationRecord>().ToTable("vaccination_records");
        vaccination.HasIndex(x => new { x.StudentId, x.Vaccine, x.DoseNumber }).IsUnique();
        Link<VaccinationRecord, Student>(vaccination, x => x.StudentId);
        Link<VaccinationRecord, KmsUser>(vaccination, x => x.RecordedById);

        var measurement = model.Entity<GrowthRecord>().ToTable("growth_records", table =>
            table.HasCheckConstraint("ck_growth_measurements", "WeightKg > 0 AND StatureCm > 0"));
        measurement.HasIndex(x => new { x.StudentId, x.MeasuredOn });
        measurement.Property(x => x.StatureMethod).HasConversion<string>().HasMaxLength(24);
        Link<GrowthRecord, Student>(measurement, x => x.StudentId);
        Link<GrowthRecord, KmsUser>(measurement, x => x.RecordedById);

        var reference = model.Entity<GrowthReference>().ToTable("growth_references");
        reference.HasIndex(x => new { x.Version, x.Sex, x.Indicator, x.Axis, x.AxisValue }).IsUnique();
        reference.HasAlternateKey(x => new { x.Id, x.Indicator }).HasName("ak_growth_reference_indicator");
        reference.Property(x => x.Indicator).HasConversion<string>().HasMaxLength(24);
        reference.Property(x => x.Axis).HasConversion<string>().HasMaxLength(24);

        var assessment = model.Entity<GrowthAssessment>().ToTable("growth_assessments");
        assessment.HasKey(x => new { x.GrowthRecordId, x.Indicator });
        assessment.Property(x => x.Indicator).HasConversion<string>().HasMaxLength(24);
        assessment.HasOne<GrowthReference>().WithMany()
            .HasForeignKey(x => new { x.GrowthReferenceId, x.Indicator })
            .HasPrincipalKey(x => new { x.Id, x.Indicator })
            .OnDelete(DeleteBehavior.Restrict);
        Link<GrowthAssessment, GrowthRecord>(assessment, x => x.GrowthRecordId);

        model.Entity<Ingredient>().ToTable("ingredients").HasIndex(x => x.Name).IsUnique();

        var movement = model.Entity<IngredientMovement>().ToTable("ingredient_movements");
        movement.HasIndex(x => new { x.IngredientId, x.RecordedAtUtc });
        Link<IngredientMovement, Ingredient>(movement, x => x.IngredientId);
        Link<IngredientMovement, KmsUser>(movement, x => x.RecordedById);

        var menu = model.Entity<WeeklyMenu>().ToTable("weekly_menus");
        menu.HasIndex(x => new { x.AgeGroupId, x.WeekStartsOn }).IsUnique();
        Link<WeeklyMenu, AgeGroup>(menu, x => x.AgeGroupId);
        Link<WeeklyMenu, KmsUser>(menu, x => x.CreatedById);

        var target = model.Entity<NutritionTarget>().ToTable("nutrition_targets", table =>
            table.HasCheckConstraint("ck_nutrition_target_energy",
                "MinEnergyKcal > 0 AND MaxEnergyKcal >= MinEnergyKcal"));
        target.HasIndex(x => new { x.AgeGroupId, x.EffectiveFrom }).IsUnique();
        Link<NutritionTarget, AgeGroup>(target, x => x.AgeGroupId);

        var portion = model.Entity<MenuPortion>().ToTable("menu_portions");
        portion.HasIndex(x => new { x.WeeklyMenuId, x.ServesOn, x.Slot });
        portion.Property(x => x.Slot).HasConversion<string>().HasMaxLength(24);
        Link<MenuPortion, WeeklyMenu>(portion, x => x.WeeklyMenuId);

        var component = model.Entity<MenuPortionIngredient>().ToTable("menu_portion_ingredients", table =>
            table.HasCheckConstraint("ck_menu_ingredient_grams", "GramsPerChild > 0"));
        component.HasKey(x => new { x.MenuPortionId, x.IngredientId });
        Link<MenuPortionIngredient, MenuPortion>(component, x => x.MenuPortionId);
        Link<MenuPortionIngredient, Ingredient>(component, x => x.IngredientId);

        var substitution = model.Entity<MenuStudentSubstitution>().ToTable("menu_student_substitutions");
        substitution.HasKey(x => new { x.MenuPortionId, x.StudentId });
        substitution.HasOne<MenuPortion>().WithMany().HasForeignKey(x => x.MenuPortionId).OnDelete(DeleteBehavior.Cascade);
        Link<MenuStudentSubstitution, Student>(substitution, x => x.StudentId);
    }

    private static void ConfigureCommunication(ModelBuilder model)
    {
        var journal = model.Entity<DailyJournal>().ToTable("daily_journals");
        journal.HasIndex(x => new { x.StudentId, x.SchoolDate }).IsUnique();
        journal.HasIndex(x => new { x.ClassroomId, x.SchoolDate });
        Link<DailyJournal, Student>(journal, x => x.StudentId);
        Link<DailyJournal, Classroom>(journal, x => x.ClassroomId);
        Link<DailyJournal, KmsUser>(journal, x => x.AuthorUserId);

        var attachment = model.Entity<JournalAttachment>().ToTable("journal_attachments");
        attachment.HasKey(x => new { x.DailyJournalId, x.StoredFileId });
        Link<JournalAttachment, DailyJournal>(attachment, x => x.DailyJournalId);
        Link<JournalAttachment, StoredFile>(attachment, x => x.StoredFileId);

        var device = model.Entity<JournalPushDevice>().ToTable("journal_push_devices");
        device.HasIndex(x => x.EndpointDigest).IsUnique();
        device.HasIndex(x => x.UserId);
        Link<JournalPushDevice, KmsUser>(device, x => x.UserId);

        var delivery = model.Entity<JournalPushDelivery>().ToTable("journal_push_deliveries");
        delivery.HasIndex(x => new { x.DeviceId, x.NotificationId }).IsUnique();
        delivery.HasIndex(x => new { x.NextAttemptAtUtc, x.Id });
        delivery.HasOne<JournalPushDevice>().WithMany().HasForeignKey(x => x.DeviceId).OnDelete(DeleteBehavior.Cascade);
        delivery.HasOne(x => x.Notification).WithMany().HasForeignKey(x => x.NotificationId).OnDelete(DeleteBehavior.Cascade);

        var message = model.Entity<Message>().ToTable("messages");
        message.HasIndex(x => new { x.StudentId, x.SenderId, x.RecipientId, x.SentAtUtc });
        message.HasIndex(x => new { x.RecipientId, x.ReadAtUtc, x.SentAtUtc });
        Link<Message, Student>(message, x => x.StudentId);
        Link<Message, KmsUser>(message, x => x.SenderId);
        Link<Message, KmsUser>(message, x => x.RecipientId);

        var notification = model.Entity<Notification>().ToTable("notifications");
        notification.HasIndex(x => new { x.RecipientId, x.EventKey }).IsUnique();
        notification.HasIndex(x => new { x.RecipientId, x.ReadAtUtc, x.CreatedAtUtc });
        Link<Notification, KmsUser>(notification, x => x.RecipientId);

        var audit = model.Entity<AuditEvent>().ToTable("audit_events");
        audit.HasIndex(x => new { x.ResourceType, x.ResourceKey, x.OccurredAtUtc });
        Link<AuditEvent, KmsUser>(audit, x => x.ActorUserId);
    }

    private static void Link<TEntity, TPrincipal>(
        EntityTypeBuilder<TEntity> entity, Expression<Func<TEntity, object?>> foreignKey)
        where TEntity : class
        where TPrincipal : class
    {
        entity.HasOne<TPrincipal>().WithMany().HasForeignKey(foreignKey).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class MySqlDateOnlyConverter() : ValueConverter<DateOnly, DateTime>(
    date => date.ToDateTime(TimeOnly.MinValue), value => DateOnly.FromDateTime(value))
{
}
