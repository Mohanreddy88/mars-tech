using HrmsApi.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsApi.Data;

public class HrmsDbContext : DbContext
{
    public HrmsDbContext(DbContextOptions<HrmsDbContext> options) : base(options) { }

    // ── DbSets ───────────────────────────────────────��────────
    public DbSet<User>                  Users                 => Set<User>();
    public DbSet<Department>            Departments           => Set<Department>();
    public DbSet<BankMaster>            BankMasters           => Set<BankMaster>();
    public DbSet<Employee>              Employees             => Set<Employee>();
    public DbSet<Attendance>            Attendances           => Set<Attendance>();
    public DbSet<Payroll>               Payrolls              => Set<Payroll>();
    public DbSet<PublicHoliday>         PublicHolidays        => Set<PublicHoliday>();
    public DbSet<Timesheet>             Timesheets            => Set<Timesheet>();
    public DbSet<LeaveType>             LeaveTypes            => Set<LeaveType>();
    public DbSet<EmployeeLeaveBalance>  EmployeeLeaveBalances => Set<EmployeeLeaveBalance>();
    public DbSet<LeaveRequest>          LeaveRequests         => Set<LeaveRequest>();
    public DbSet<AttendancePeriod>      AttendancePeriods     => Set<AttendancePeriod>();
    public DbSet<AttendancePeriodDay>   AttendancePeriodDays  => Set<AttendancePeriodDay>();
    public DbSet<PayrollAttendancePeriod> PayrollAttendancePeriods => Set<PayrollAttendancePeriod>();
    public DbSet<PayrollLeaveRequest>   PayrollLeaveRequests  => Set<PayrollLeaveRequest>();
    public DbSet<PayrollAdjustment>     PayrollAdjustments    => Set<PayrollAdjustment>();
    public DbSet<Notification>          Notifications         => Set<Notification>();
    public DbSet<AuditLog>              AuditLogs             => Set<AuditLog>();
    public DbSet<CompanySettings>       CompanySettings       => Set<CompanySettings>();
    public DbSet<StatutoryRateSet>      StatutoryRateSets     => Set<StatutoryRateSet>();
    public DbSet<IndiaStatutoryRateSet> IndiaStatutoryRateSets => Set<IndiaStatutoryRateSet>();
    public DbSet<LeaveAttachment>       LeaveAttachments      => Set<LeaveAttachment>();
    public DbSet<UserSession>           UserSessions          => Set<UserSession>();
    public DbSet<DeviceToken>           DeviceTokens          => Set<DeviceToken>();

    // ── School features ──
    public DbSet<SchoolClass>           SchoolClasses         => Set<SchoolClass>();
    public DbSet<SchoolClassTeacher>    SchoolClassTeachers   => Set<SchoolClassTeacher>();
    public DbSet<Student>               Students              => Set<Student>();
    public DbSet<Parent>                Parents               => Set<Parent>();
    public DbSet<StudentParent>         StudentParents        => Set<StudentParent>();
    public DbSet<AcademicYear>          AcademicYears         => Set<AcademicYear>();
    public DbSet<StudentEnrolment>      StudentEnrolments     => Set<StudentEnrolment>();
    public DbSet<StudentAdmission>      StudentAdmissions     => Set<StudentAdmission>();
    public DbSet<StudentDocument>       StudentDocuments      => Set<StudentDocument>();
    public DbSet<TransferCertificate>   TransferCertificates  => Set<TransferCertificate>();
    public DbSet<IssuedCertificate>     IssuedCertificates    => Set<IssuedCertificate>();
    public DbSet<CertificateKind>       CertificateKinds      => Set<CertificateKind>();
    public DbSet<Subject>               Subjects              => Set<Subject>();
    public DbSet<ClassSubject>          ClassSubjects         => Set<ClassSubject>();
    public DbSet<Exam>                  Exams                 => Set<Exam>();
    public DbSet<ExamClass>             ExamClasses           => Set<ExamClass>();
    public DbSet<ExamMark>              ExamMarks             => Set<ExamMark>();
    public DbSet<ExamRemark>            ExamRemarks           => Set<ExamRemark>();
    public DbSet<ExamAttendance>        ExamAttendances       => Set<ExamAttendance>();
    public DbSet<ExamPublication>       ExamPublications      => Set<ExamPublication>();
    public DbSet<ExamFeeWaiver>         ExamFeeWaivers        => Set<ExamFeeWaiver>();
    public DbSet<ExamArea>              ExamAreas             => Set<ExamArea>();
    public DbSet<ExamAreaGrade>         ExamAreaGrades        => Set<ExamAreaGrade>();
    public DbSet<GradeBand>             GradeBands            => Set<GradeBand>();
    public DbSet<ExamSchedule>          ExamSchedules         => Set<ExamSchedule>();
    public DbSet<HallTicketIssue>       HallTicketIssues      => Set<HallTicketIssue>();
    public DbSet<Announcement>          Announcements         => Set<Announcement>();
    public DbSet<AnnouncementRead>      AnnouncementReads     => Set<AnnouncementRead>();
    public DbSet<SchoolBanner>          SchoolBanners         => Set<SchoolBanner>();
    public DbSet<Conversation>          Conversations         => Set<Conversation>();
    public DbSet<ChatMessage>           ChatMessages          => Set<ChatMessage>();
    public DbSet<ChatAttachment>        ChatAttachments       => Set<ChatAttachment>();
    public DbSet<ConversationRead>      ConversationReads     => Set<ConversationRead>();
    public DbSet<StudentAttendance>     StudentAttendance     => Set<StudentAttendance>();
    public DbSet<ParentNote>            ParentNotes           => Set<ParentNote>();
    public DbSet<PickupPerson>          PickupPeople          => Set<PickupPerson>();
    public DbSet<DailyReport>           DailyReports          => Set<DailyReport>();
    public DbSet<DailyReportPhoto>      DailyReportPhotos     => Set<DailyReportPhoto>();
    public DbSet<FeeItem>               FeeItems              => Set<FeeItem>();
    public DbSet<StudentFeeAddOn>       StudentFeeAddOns      => Set<StudentFeeAddOn>();
    public DbSet<FeeInvoice>            FeeInvoices           => Set<FeeInvoice>();
    public DbSet<FeeInvoiceLine>        FeeInvoiceLines       => Set<FeeInvoiceLine>();
    public DbSet<FeePayment>            FeePayments           => Set<FeePayment>();
    public DbSet<FeePaymentClaim>       FeePaymentClaims      => Set<FeePaymentClaim>();
    public DbSet<FeePriceList>          FeePriceLists         => Set<FeePriceList>();
    public DbSet<FeePriceSession>       FeePriceSessions      => Set<FeePriceSession>();
    public DbSet<FeePriceCharge>        FeePriceCharges       => Set<FeePriceCharge>();
    public DbSet<FeeHead>               FeeHeads              => Set<FeeHead>();
    public DbSet<FeeHeadClass>          FeeHeadClasses        => Set<FeeHeadClass>();
    public DbSet<FeeCheque>             FeeCheques            => Set<FeeCheque>();
    public DbSet<FeeReceipt>            FeeReceipts           => Set<FeeReceipt>();
    public DbSet<OnlinePayment>         OnlinePayments        => Set<OnlinePayment>();
    public DbSet<WhatsAppMessage>       WhatsAppMessages      => Set<WhatsAppMessage>();
    public DbSet<SmsMessage>            SmsMessages           => Set<SmsMessage>();
    public DbSet<StudentCredit>         StudentCredits        => Set<StudentCredit>();
    public DbSet<StudentDeposit>        StudentDeposits       => Set<StudentDeposit>();
    public DbSet<FeeStructure>          FeeStructures         => Set<FeeStructure>();
    public DbSet<FeeStructureClass>     FeeStructureClasses   => Set<FeeStructureClass>();
    public DbSet<FeeStructureItem>      FeeStructureItems     => Set<FeeStructureItem>();
    public DbSet<FeeStructureTerm>      FeeStructureTerms     => Set<FeeStructureTerm>();
    public DbSet<StudentFeePlan>        StudentFeePlans       => Set<StudentFeePlan>();
    public DbSet<TimetableSlot>         TimetableSlots        => Set<TimetableSlot>();
    public DbSet<TimetableLog>          TimetableLogs         => Set<TimetableLog>();
    public DbSet<ProfilePhoto>          ProfilePhotos         => Set<ProfilePhoto>();
    public DbSet<Story>                 Stories               => Set<Story>();
    public DbSet<StoryMedia>            StoryMedia            => Set<StoryMedia>();
    public DbSet<Homework>              Homework              => Set<Homework>();
    public DbSet<HomeworkFile>          HomeworkFiles         => Set<HomeworkFile>();
    public DbSet<HomeworkDone>          HomeworkDone          => Set<HomeworkDone>();
    public DbSet<Enquiry>               Enquiries             => Set<Enquiry>();
    public DbSet<EnquiryFollowUp>       EnquiryFollowUps      => Set<EnquiryFollowUp>();
    public DbSet<EnquiryStaff>          EnquiryStaff          => Set<EnquiryStaff>();
    public DbSet<TransportBus>          TransportBuses        => Set<TransportBus>();
    public DbSet<TransportPerson>       TransportPeople       => Set<TransportPerson>();
    public DbSet<TransportRoute>        TransportRoutes       => Set<TransportRoute>();
    public DbSet<TransportStop>         TransportStops        => Set<TransportStop>();
    public DbSet<StudentTransport>      StudentTransports     => Set<StudentTransport>();
    public DbSet<TransportTrip>         TransportTrips        => Set<TransportTrip>();
    public DbSet<TransportTripChild>    TransportTripChildren => Set<TransportTripChild>();
    public DbSet<MoneyType>             MoneyTypes            => Set<MoneyType>();
    public DbSet<MoneyEntry>            MoneyEntries          => Set<MoneyEntry>();
    public DbSet<ExpenseStaff>          ExpenseStaff          => Set<ExpenseStaff>();
    public DbSet<DayBookStart>          DayBookStarts         => Set<DayBookStart>();
    public DbSet<DayBookLine>           DayBookLines          => Set<DayBookLine>();
    public DbSet<DayBookClose>          DayBookCloses         => Set<DayBookClose>();
    public DbSet<LibraryCategory>       LibraryCategories     => Set<LibraryCategory>();
    public DbSet<LibraryBook>           LibraryBooks          => Set<LibraryBook>();
    public DbSet<LibraryCopy>           LibraryCopies         => Set<LibraryCopy>();
    public DbSet<LibraryLoan>           LibraryLoans          => Set<LibraryLoan>();
    public DbSet<LibraryReservation>    LibraryReservations   => Set<LibraryReservation>();
    public DbSet<LibraryStockCheck>     LibraryStockChecks    => Set<LibraryStockCheck>();
    public DbSet<LibraryStockCopy>      LibraryStockCopies    => Set<LibraryStockCopy>();
    public DbSet<LibraryStaff>          LibraryStaff          => Set<LibraryStaff>();
    public DbSet<StoreItem>             StoreItems            => Set<StoreItem>();
    public DbSet<StoreSize>             StoreSizes            => Set<StoreSize>();
    public DbSet<StoreSet>              StoreSets             => Set<StoreSet>();
    public DbSet<StoreSale>             StoreSales            => Set<StoreSale>();
    public DbSet<StoreSaleLine>         StoreSaleLines        => Set<StoreSaleLine>();
    public DbSet<StorePayment>          StorePayments         => Set<StorePayment>();
    public DbSet<StorePurchase>         StorePurchases        => Set<StorePurchase>();
    public DbSet<StorePurchaseLine>     StorePurchaseLines    => Set<StorePurchaseLine>();
    public DbSet<StoreMove>             StoreMoves            => Set<StoreMove>();
    public DbSet<StoreStaff>            StoreStaff            => Set<StoreStaff>();
    public DbSet<GateVisit>             GateVisits            => Set<GateVisit>();
    public DbSet<GatePass>              GatePasses            => Set<GatePass>();
    public DbSet<GateBlock>             GateBlocks            => Set<GateBlock>();
    public DbSet<GateStaff>             GateStaff             => Set<GateStaff>();
    public DbSet<BotFaq>                BotFaqs               => Set<BotFaq>();
    public DbSet<BotUnanswered>         BotUnansweredQuestions => Set<BotUnanswered>();
    public DbSet<BotAiUsage>            BotAiUsageLog         => Set<BotAiUsage>();
    public DbSet<Branch>                Branches              => Set<Branch>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // ── CompanySettings (single row, Id = 1) ─────────────
        modelBuilder.Entity<CompanySettings>(e =>
        {
            e.ToTable("CompanySettings");
            e.Property(x => x.Id).ValueGeneratedNever();
        });

        // ── IndiaStatutoryRateSet (PF / ESI / PT / TDS rates by effective date) ──
        modelBuilder.Entity<IndiaStatutoryRateSet>(e =>
        {
            e.ToTable("IndiaStatutoryRateSets");
            e.Property(x => x.Name).IsRequired().HasMaxLength(100);
            e.Property(x => x.EffectiveFrom).HasColumnType("date");
            e.Property(x => x.Notes).HasMaxLength(1000);
            e.Property(x => x.PtState).IsRequired().HasMaxLength(40);
            e.Property(x => x.PtSlabsJson).IsRequired();
            e.Property(x => x.TdsBandsJson).IsRequired();
            foreach (var p in new[] { "PfEmployeeRate", "PfEmployerRate", "EpsRate", "EsiEmployeeRate", "EsiEmployerRate", "TdsCessRate" })
                e.Property<decimal>(p).HasPrecision(6, 3);
            foreach (var p in new[] { "PfWageCeiling", "EsiWageLimit", "TdsStandardDeduction", "TdsRebateLimit", "TdsRebateMax" })
                e.Property<decimal>(p).HasPrecision(18, 2);
            e.HasIndex(x => x.EffectiveFrom).IsUnique();
        });

        // ── StatutoryRateSet (EPF / SOCSO / EIS / PCB rates by effective date) ──
        modelBuilder.Entity<StatutoryRateSet>(e =>
        {
            e.ToTable("StatutoryRateSets");
            e.Property(x => x.Name).IsRequired().HasMaxLength(100);
            e.Property(x => x.Notes).HasMaxLength(500);
            e.HasIndex(x => x.EffectiveFrom).IsUnique();
            e.Property(x => x.EpfEmployeeRate).HasPrecision(6, 3);
            e.Property(x => x.EpfEmployerRate).HasPrecision(6, 3);
            e.Property(x => x.EpfEmployerRateAboveThreshold).HasPrecision(6, 3);
            e.Property(x => x.EpfEmployerThreshold).HasPrecision(18, 2);
            e.Property(x => x.EisEmployeeRate).HasPrecision(6, 3);
            e.Property(x => x.EisEmployerRate).HasPrecision(6, 3);
            e.Property(x => x.EisWageCeiling).HasPrecision(18, 2);
            e.Property(x => x.TaxPersonalRelief).HasPrecision(18, 2);
            e.Property(x => x.SocsoBandsJson).IsRequired();
            e.Property(x => x.TaxBandsJson).IsRequired();
        });

        // ── BankMaster ────────────────────────────────────────
        modelBuilder.Entity<BankMaster>(e =>
        {
            e.ToTable("BankMaster");
        });

        // ── User ──────────────────────────────────────────────
        // DB has: Id, Username, Email, PasswordHash, Role, IsActive, CreatedAt,
        //         PasswordResetToken, PasswordResetTokenExpiry — all mapped
        modelBuilder.Entity<User>(e =>
        {

            e.Property(x => x.Email).HasMaxLength(255);
            e.HasIndex(x => x.Email)
             .IsUnique()
             .HasFilter("\"Email\" IS NOT NULL AND \"Email\" <> ''");
        });

        // ── Department ────────────────────────────────────────
        // DB has: Id, Name, Description, IsActive, CreatedAt — all match
        modelBuilder.Entity<Department>(e =>
        {
            e.ToTable("Departments");
        });

        // ── Employee ──────────────────────────────────────────
        // DB columns: FirstName, LastName, PhoneNumber, JoiningDate, BankAccountNumber
        // Model uses: Name, Phone, JoinDate, AccountNumber — map them
        // DB has all model columns directly — Name, Phone, JoinDate, AccountNumber match exactly
        // IcPassport, TaxNumber, ProfilePicture also exist in DB — all mapped, no ignores
        modelBuilder.Entity<Employee>(e =>
        {
            e.Property(x => x.EmployeeCode).IsRequired().HasMaxLength(20);
            e.HasIndex(x => x.EmployeeCode).IsUnique();
            e.Property(x => x.Salary).HasPrecision(18, 2);
            e.Property(x => x.EpfEmployeeRateOverride).HasPrecision(6, 3);
            e.Property(x => x.Uan).HasMaxLength(12);
            e.Property(x => x.AadhaarEncrypted).HasMaxLength(200);
            e.Property(x => x.EsiNumber).HasMaxLength(17);
            e.Property(x => x.PfBasicDa).HasPrecision(18, 2);
            e.Property(x => x.EpfEmployerRateOverride).HasPrecision(6, 3);

            e.HasOne(x => x.Department)
             .WithMany(d => d.Employees)
             .HasForeignKey(x => x.DepartmentId)
             .OnDelete(DeleteBehavior.SetNull);

            e.HasOne(x => x.Bank)
             .WithMany(b => b.Employees)
             .HasForeignKey(x => x.BankId)
             .OnDelete(DeleteBehavior.SetNull);
        });

        // ── Payroll ───────────────────────────────────────────
        // DB has all model columns directly — no renames, no ignores needed
        modelBuilder.Entity<Payroll>(e =>
        {
            e.Property(x => x.BasicSalary).HasPrecision(18, 2);
            e.Property(x => x.Allowances).HasPrecision(18, 2);
            e.Property(x => x.Deductions).HasPrecision(18, 2);
            e.Property(x => x.EpfAmount).HasPrecision(18, 2);
            e.Property(x => x.SocsoAmount).HasPrecision(18, 2);
            e.Property(x => x.TaxAmount).HasPrecision(18, 2);
            e.Property(x => x.EisAmount).HasPrecision(18, 2);
            e.Property(x => x.EpfEmployerAmount).HasPrecision(18, 2);
            e.Property(x => x.SocsoEmployerAmount).HasPrecision(18, 2);
            e.Property(x => x.EisEmployerAmount).HasPrecision(18, 2);
            e.Property(x => x.EpfEmployeeRate).HasPrecision(6, 3);
            e.Property(x => x.EpfEmployerRate).HasPrecision(6, 3);
            e.Property(x => x.StatutoryRateSetName).HasMaxLength(100);
            e.Property(x => x.StatutoryCountry).IsRequired().HasMaxLength(2).HasDefaultValue("MY");
            e.Property(x => x.PfWages).HasPrecision(18, 2);
            e.Property(x => x.EpsWages).HasPrecision(18, 2);
            e.Property(x => x.EpsEmployerAmount).HasPrecision(18, 2);
            e.Property(x => x.EsiWages).HasPrecision(18, 2);
            e.Property(x => x.LopDeduction).HasPrecision(18, 2);
            e.Property(x => x.GrossIncome).HasPrecision(18, 2);
            e.Property(x => x.NetSalary).HasPrecision(18, 2);
            e.Property(x => x.AttendanceHours).HasPrecision(10, 2);
            e.Property(x => x.ExpectedHours).HasPrecision(10, 2);

            e.HasOne(x => x.Approver)
             .WithMany()
             .HasForeignKey(x => x.ApprovedBy)
             .OnDelete(DeleteBehavior.Restrict);

            e.HasOne(x => x.Processor)
             .WithMany()
             .HasForeignKey(x => x.ProcessedBy)
             .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Payroll>()
            .HasOne(p => p.Employee)
            .WithMany(e => e.Payrolls)
            .HasForeignKey(p => p.EmployeeId)
            .OnDelete(DeleteBehavior.Cascade);

        // One payroll record per employee per month/year
        modelBuilder.Entity<Payroll>()
            .HasIndex(p => new { p.EmployeeId, p.Month, p.Year })
            .IsUnique();

        // ── PayrollAttendancePeriod ───────────────────────────
        // DB has: Id, PayrollId, AttendancePeriodId, HoursWorked, CreatedAt — all mapped
        modelBuilder.Entity<PayrollAttendancePeriod>(e =>
        {
            e.Property(x => x.HoursWorked).HasPrecision(10, 2);

            e.HasOne(x => x.Payroll)
             .WithMany(p => p.AttendancePeriods)
             .HasForeignKey(x => x.PayrollId)
             .OnDelete(DeleteBehavior.Cascade);

            e.HasOne(x => x.AttendancePeriod)
             .WithMany()
             .HasForeignKey(x => x.AttendancePeriodId)
             .OnDelete(DeleteBehavior.Restrict);

            e.HasIndex(x => new { x.PayrollId, x.AttendancePeriodId }).IsUnique();
        });

        // ── PayrollLeaveRequest ───────────────────────────────
        // DB has: Id, PayrollId, LeaveRequestId, LeaveDays, IsPaid, DeductionAmount, CreatedAt — all mapped
        modelBuilder.Entity<PayrollLeaveRequest>(e =>
        {
            e.Property(x => x.LeaveDays).HasPrecision(5, 2);
            e.Property(x => x.DeductionAmount).HasPrecision(10, 2);

            e.HasOne(x => x.Payroll)
             .WithMany(p => p.LeaveRequests)
             .HasForeignKey(x => x.PayrollId)
             .OnDelete(DeleteBehavior.Cascade);

            e.HasOne(x => x.LeaveRequest)
             .WithMany()
             .HasForeignKey(x => x.LeaveRequestId)
             .OnDelete(DeleteBehavior.Restrict);

            e.HasIndex(x => new { x.PayrollId, x.LeaveRequestId }).IsUnique();
        });

        // ── PayrollAdjustment ─────────────────────────────────
        // DB has: Id, PayrollId, AdjustmentType, Description, Amount, CreatedBy, CreatedAt — all match
        modelBuilder.Entity<PayrollAdjustment>(e =>
        {
            e.Property(x => x.Amount).HasPrecision(10, 2);

            e.HasOne(x => x.Payroll)
             .WithMany(p => p.Adjustments)
             .HasForeignKey(x => x.PayrollId)
             .OnDelete(DeleteBehavior.Cascade);

            e.HasOne(x => x.Creator)
             .WithMany()
             .HasForeignKey(x => x.CreatedBy)
             .OnDelete(DeleteBehavior.Restrict);
        });

        // ── Attendance ────────────────────────────────────────
        // DB has: Id, EmployeeId, Date, TimeIn, TimeOut, WorkHours, Status, Remarks, CreatedAt
        modelBuilder.Entity<Attendance>(e =>
        {
            e.Property(x => x.WorkHours).HasPrecision(10, 2);
            e.Property(x => x.CheckIn).HasColumnName("TimeIn");
            e.Property(x => x.CheckOut).HasColumnName("TimeOut");

            e.HasOne(x => x.Employee)
             .WithMany(emp => emp.Attendances)
             .HasForeignKey(x => x.EmployeeId)
             .OnDelete(DeleteBehavior.Cascade);
        });

        // One attendance record per employee per calendar day
        modelBuilder.Entity<Attendance>()
            .HasIndex(a => new { a.EmployeeId, a.Date })
            .IsUnique();

        // ── AttendancePeriod ──────────────────────────────────
        // DB has: Id, EmployeeId, StartDate, EndDate, Status, CreatedAt,
        //         SubmittedAt, ApprovedAt, RejectedAt, ApprovedBy,
        //         RejectedBy, RejectionReason, Remarks — all mapped
        modelBuilder.Entity<AttendancePeriod>(e =>
        {
            e.HasOne(x => x.Employee)
             .WithMany()
             .HasForeignKey(x => x.EmployeeId)
             .OnDelete(DeleteBehavior.Cascade);

            e.HasIndex(x => new { x.EmployeeId, x.StartDate, x.EndDate }).IsUnique();
        });

        // ── AttendancePeriodDay ───────────────────────────────
        // DB has: Id, AttendancePeriodId, Date, Hours, Note,
        //         Remarks, IsPublicHoliday, IsWeekend — all mapped
        modelBuilder.Entity<AttendancePeriodDay>(e =>
        {
            e.Property(x => x.Hours).HasPrecision(5, 2);

            e.HasOne(x => x.AttendancePeriod)
             .WithMany(ap => ap.Days)
             .HasForeignKey(x => x.AttendancePeriodId)
             .OnDelete(DeleteBehavior.Cascade);

            e.HasIndex(x => new { x.AttendancePeriodId, x.Date }).IsUnique();
        });

        // ── PublicHoliday ─────────────────────────────────────
        // DB has: Id, Name, Date, Year, IsNational, State, Description, CreatedAt — all match
        // (no ignores needed)

        // ── Notification ──────────────────────────────────────
        // DB has: Id, UserId, Title, Message, Type, Link, IsRead, CreatedAt, ReadAt — all mapped
        // No ignores needed

        // ── Timesheet ─────────────────────────────────────────
        modelBuilder.Entity<Timesheet>(e =>
        {
            e.Property(x => x.TotalWorkHours).HasPrecision(10, 2);

            e.HasOne(x => x.Employee)
             .WithMany()
             .HasForeignKey(x => x.EmployeeId)
             .OnDelete(DeleteBehavior.Cascade);

            e.HasIndex(x => new { x.EmployeeId, x.Year, x.Month }).IsUnique();
        });

        // ── LeaveType ─────────────────────────────────────────
        // DB has: Id, Name, Code, Description, DefaultDaysPerYear, IsActive,
        //         RequiresApproval, IsPaid, CreatedAt — all match

        // ── EmployeeLeaveBalance ──────────────────────────────
        // DB has: Id, EmployeeId, LeaveTypeId, Year, TotalDays, UsedDays,
        //         BalanceDays, CarryForwardDays, CreatedAt, UpdatedAt — all match
        modelBuilder.Entity<EmployeeLeaveBalance>(e =>
        {
            e.Property(x => x.TotalDays).HasPrecision(5, 2);
            e.Property(x => x.UsedDays).HasPrecision(5, 2);
            e.Property(x => x.BalanceDays).HasPrecision(5, 2);
            e.Property(x => x.CarryForwardDays).HasPrecision(5, 2);

            e.HasOne(x => x.Employee)
             .WithMany()
             .HasForeignKey(x => x.EmployeeId)
             .OnDelete(DeleteBehavior.Cascade);

            e.HasOne(x => x.LeaveType)
             .WithMany(lt => lt.LeaveBalances)
             .HasForeignKey(x => x.LeaveTypeId)
             .OnDelete(DeleteBehavior.Cascade);

            e.HasIndex(x => new { x.EmployeeId, x.LeaveTypeId, x.Year }).IsUnique();
        });

        // ── LeaveRequest ──────────────────────────────────────
        // DB has all model columns directly — RequestedOn, ApprovedOn, ApprovalRemarks,
        // CancelledOn, CancellationReason all match — no renames, no ignores
        modelBuilder.Entity<LeaveRequest>(e =>
        {
            e.Property(x => x.TotalDays).HasPrecision(5, 2);

            e.HasOne(x => x.Employee)
             .WithMany()
             .HasForeignKey(x => x.EmployeeId)
             .OnDelete(DeleteBehavior.Cascade);

            e.HasOne(x => x.LeaveType)
             .WithMany(lt => lt.LeaveRequests)
             .HasForeignKey(x => x.LeaveTypeId)
             .OnDelete(DeleteBehavior.Restrict);
        });

        // ── LeaveAttachment (MC letter etc.; one per leave request) ──
        modelBuilder.Entity<LeaveAttachment>(e =>
        {
            e.ToTable("LeaveAttachments");
            e.Property(x => x.FileName).IsRequired().HasMaxLength(255);
            e.Property(x => x.ContentType).IsRequired().HasMaxLength(100);
            e.Property(x => x.Data).IsRequired();
            e.HasIndex(x => x.LeaveRequestId).IsUnique();

            e.HasOne(x => x.LeaveRequest)
             .WithMany()
             .HasForeignKey(x => x.LeaveRequestId)
             .OnDelete(DeleteBehavior.Cascade);
        });

        // ── Login sessions: one per signed-in browser / phone ──
        modelBuilder.Entity<UserSession>(e =>
        {
            e.Property(x => x.Id).HasMaxLength(64);
            e.Property(x => x.RefreshTokenHash).IsRequired().HasMaxLength(64);
            e.HasIndex(x => x.RefreshTokenHash).IsUnique();
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<User>().Property(x => x.CurrentSessionId).HasMaxLength(64);
        modelBuilder.Entity<User>().Property(x => x.RefreshTokenHash).HasMaxLength(64);

        // ── Push notification devices ──
        modelBuilder.Entity<DeviceToken>(e =>
        {
            e.Property(x => x.Token).HasMaxLength(512).IsRequired();
            e.Property(x => x.Platform).HasMaxLength(20);
            e.HasIndex(x => x.Token).IsUnique();
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        ConfigureSchool(modelBuilder);
        ConfigureBranches(modelBuilder);   // after the school tables: branch filters and keys
    }

    /// <summary>School features: classes, children, parents, announcements, messages.</summary>
    private static void ConfigureSchool(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<SchoolClass>(e =>
        {
            e.Property(x => x.Name).IsRequired().HasMaxLength(50);
            e.Property(x => x.Description).HasMaxLength(200);
            e.Property(x => x.Standard).HasMaxLength(20);
            e.Property(x => x.Section).HasMaxLength(10);
            e.Property(x => x.Medium).HasMaxLength(20);
            e.HasIndex(x => x.Name).IsUnique();
            // Deleting a teacher's employee record leaves the class without a teacher
            e.HasOne(x => x.ClassTeacher).WithMany().HasForeignKey(x => x.ClassTeacherId).OnDelete(DeleteBehavior.SetNull);
        });

        // Other teachers of a class (the lead is SchoolClass.ClassTeacherId)
        modelBuilder.Entity<SchoolClassTeacher>(e =>
        {
            e.ToTable("SchoolClassTeachers");
            e.HasKey(x => new { x.ClassId, x.EmployeeId });
            e.HasOne(x => x.Class).WithMany(c => c.Teachers).HasForeignKey(x => x.ClassId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Employee).WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => x.EmployeeId);
        });

        modelBuilder.Entity<Student>(e =>
        {
            e.Property(x => x.FullName).IsRequired().HasMaxLength(150);
            e.Property(x => x.AdmissionNo).HasMaxLength(30);
            e.Property(x => x.Gender).HasMaxLength(10);
            e.Property(x => x.SessionType).IsRequired().HasMaxLength(20);
            e.Property(x => x.MedicalNotes).HasMaxLength(1000);
            e.Property(x => x.EmergencyContactName).HasMaxLength(150);
            e.Property(x => x.EmergencyContactPhone).HasMaxLength(30);
            e.Property(x => x.Notes).HasMaxLength(1000);
            e.HasIndex(x => x.ClassId);
            e.HasOne(x => x.Class).WithMany(c => c.Students).HasForeignKey(x => x.ClassId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Parent>(e =>
        {
            e.Property(x => x.FullName).IsRequired().HasMaxLength(150);
            e.Property(x => x.Email).HasMaxLength(150);
            e.Property(x => x.Phone).HasMaxLength(30);
            e.Property(x => x.Relationship).IsRequired().HasMaxLength(20);
            e.Property(x => x.Occupation).HasMaxLength(100);
            e.Property(x => x.Qualification).HasMaxLength(100);
            e.Property(x => x.AnnualIncome).HasPrecision(14, 2);
            e.HasIndex(x => x.UserId).IsUnique();
            // The login is removed with the parent (ParentsController deletes both)
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<StudentParent>(e =>
        {
            e.HasKey(x => new { x.StudentId, x.ParentId });
            e.HasIndex(x => x.ParentId);
            e.HasOne(x => x.Student).WithMany(s => s.Parents).HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Parent).WithMany(p => p.Children).HasForeignKey(x => x.ParentId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Announcement>(e =>
        {
            e.Property(x => x.Title).IsRequired().HasMaxLength(150);
            e.Property(x => x.Body).IsRequired().HasMaxLength(4000);
            e.Property(x => x.CreatedByName).IsRequired().HasMaxLength(150);
            e.Property(x => x.AttachmentName).HasMaxLength(255);
            e.Property(x => x.AttachmentContentType).HasMaxLength(100);
            e.HasIndex(x => x.CreatedAt);
            e.HasOne(x => x.Class).WithMany().HasForeignKey(x => x.ClassId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<SchoolBanner>(e =>
        {
            e.Property(x => x.Title).IsRequired().HasMaxLength(SchoolBanner.MaxTitle);
            e.Property(x => x.Text).HasMaxLength(SchoolBanner.MaxText);
            e.Property(x => x.ButtonText).HasMaxLength(SchoolBanner.MaxButton);
            e.Property(x => x.Link).HasMaxLength(SchoolBanner.MaxLink);
            e.Property(x => x.Theme).IsRequired().HasMaxLength(20);
            e.Property(x => x.ImageContentType).HasMaxLength(50);
            e.Property(x => x.CreatedByName).IsRequired().HasMaxLength(150);
            e.HasIndex(x => new { x.IsActive, x.SortOrder });
            e.HasOne(x => x.Class).WithMany().HasForeignKey(x => x.ClassId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<AnnouncementRead>(e =>
        {
            e.HasKey(x => new { x.AnnouncementId, x.UserId });
            e.HasOne(x => x.Announcement).WithMany().HasForeignKey(x => x.AnnouncementId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Conversation>(e =>
        {
            e.Property(x => x.Kind).IsRequired().HasMaxLength(20);
            e.Property(x => x.Subject).IsRequired().HasMaxLength(Conversation.MaxSubjectLength).HasDefaultValue(Conversation.DefaultSubject);
            e.Property(x => x.Status).IsRequired().HasMaxLength(10).HasDefaultValue(Conversation.Open);
            e.Property(x => x.ClosedByName).HasMaxLength(150);
            // Many conversations per child and kind (one per subject)
            e.HasIndex(x => new { x.StudentId, x.Kind });
            e.HasIndex(x => x.LastMessageAt);
            e.HasOne(x => x.Student).WithMany().HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ChatMessage>(e =>
        {
            e.ToTable("ChatMessages");
            e.Property(x => x.SenderName).IsRequired().HasMaxLength(150);
            e.Property(x => x.SenderRole).IsRequired().HasMaxLength(20);
            e.Property(x => x.Body).IsRequired().HasMaxLength(ChatMessage.MaxBodyLength);
            e.HasIndex(x => new { x.ConversationId, x.Id });
            e.HasOne(x => x.Conversation).WithMany(c => c.Messages).HasForeignKey(x => x.ConversationId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ChatAttachment>(e =>
        {
            e.ToTable("ChatAttachments");
            e.Property(x => x.FileName).IsRequired().HasMaxLength(255);
            e.Property(x => x.ContentType).IsRequired().HasMaxLength(100);
            e.Property(x => x.Data).IsRequired();
            e.HasIndex(x => x.MessageId).IsUnique();
            e.HasOne(x => x.Message).WithOne(m => m.Attachment).HasForeignKey<ChatAttachment>(x => x.MessageId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ConversationRead>(e =>
        {
            e.HasKey(x => new { x.ConversationId, x.UserId });
            e.HasOne(x => x.Conversation).WithMany().HasForeignKey(x => x.ConversationId).OnDelete(DeleteBehavior.Cascade);
        });

        ConfigureSchoolDay(modelBuilder);
        ConfigureSchoolFees(modelBuilder);
        ConfigureAdmission(modelBuilder);
        ConfigureExams(modelBuilder);
        ConfigureAssistant(modelBuilder);
    }

    /// <summary>School phase 3: attendance, parents' notes, daily reports.</summary>
    private static void ConfigureSchoolDay(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<StudentAttendance>(e =>
        {
            e.ToTable("StudentAttendance");
            e.Property(x => x.Date).HasColumnType("date");
            e.Property(x => x.Status).IsRequired().HasMaxLength(20);
            e.Property(x => x.CheckInBy).HasMaxLength(150);
            e.Property(x => x.CheckOutBy).HasMaxLength(150);
            e.Property(x => x.PickedUpBy).HasMaxLength(150);
            e.Property(x => x.AbsenceReason).HasMaxLength(300);
            e.HasIndex(x => new { x.StudentId, x.Date }).IsUnique();
            e.HasIndex(x => x.Date);
            e.HasOne(x => x.Student).WithMany().HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<PickupPerson>(e =>
        {
            e.ToTable("PickupPeople");
            e.Property(x => x.FullName).IsRequired().HasMaxLength(150);
            e.Property(x => x.Relationship).IsRequired().HasMaxLength(50);
            e.Property(x => x.Phone).HasMaxLength(30);
            e.Property(x => x.Note).HasMaxLength(300);
            e.Property(x => x.Status).IsRequired().HasMaxLength(20);
            e.Property(x => x.AddedByName).IsRequired().HasMaxLength(150);
            e.Property(x => x.DecidedByName).HasMaxLength(150);
            e.Property(x => x.RejectReason).HasMaxLength(300);
            e.HasIndex(x => new { x.StudentId, x.Status });
            e.HasIndex(x => x.Status);
            e.HasOne(x => x.Student).WithMany().HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ParentNote>(e =>
        {
            e.Property(x => x.Kind).IsRequired().HasMaxLength(20);
            e.Property(x => x.FromDate).HasColumnType("date");
            e.Property(x => x.ToDate).HasColumnType("date");
            e.Property(x => x.PickupName).HasMaxLength(150);
            e.Property(x => x.PickupPhone).HasMaxLength(30);
            e.Property(x => x.PickupTime).HasMaxLength(5);
            e.Property(x => x.Message).HasMaxLength(1000);
            e.Property(x => x.CreatedByName).IsRequired().HasMaxLength(150);
            e.Property(x => x.SeenByName).HasMaxLength(150);
            e.HasIndex(x => new { x.StudentId, x.FromDate });
            e.HasIndex(x => x.ToDate);
            e.HasOne(x => x.Student).WithMany().HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<DailyReport>(e =>
        {
            e.Property(x => x.Date).HasColumnType("date");
            e.Property(x => x.Breakfast).HasMaxLength(10);
            e.Property(x => x.Lunch).HasMaxLength(10);
            e.Property(x => x.Snack).HasMaxLength(10);
            e.Property(x => x.NapFrom).HasMaxLength(5);
            e.Property(x => x.NapTo).HasMaxLength(5);
            e.Property(x => x.Toilet).HasMaxLength(200);
            e.Property(x => x.Mood).HasMaxLength(20);
            e.Property(x => x.Activities).HasMaxLength(1000);
            e.Property(x => x.TeacherNote).HasMaxLength(1000);
            e.Property(x => x.UpdatedByName).IsRequired().HasMaxLength(150);
            e.HasIndex(x => new { x.StudentId, x.Date }).IsUnique();
            e.HasIndex(x => x.Date);
            e.HasOne(x => x.Student).WithMany().HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<DailyReportPhoto>(e =>
        {
            e.Property(x => x.FileName).IsRequired().HasMaxLength(255);
            e.Property(x => x.ContentType).IsRequired().HasMaxLength(100);
            e.Property(x => x.Data).IsRequired();
            e.HasIndex(x => x.DailyReportId);
            e.HasOne(x => x.Report).WithMany(r => r.Photos).HasForeignKey(x => x.DailyReportId).OnDelete(DeleteBehavior.Cascade);
        });
    }

    /// <summary>School phase 4: fee items, add-ons, invoices, payments.</summary>
    /// <summary>Help chatbot: admins' questions and answers, and questions it couldn't answer.</summary>
    private static void ConfigureAssistant(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<BotFaq>(e =>
        {
            e.Property(x => x.Category).IsRequired().HasMaxLength(BotFaq.MaxCategoryLength);
            e.Property(x => x.Question).IsRequired().HasMaxLength(BotFaq.MaxQuestionLength);
            e.Property(x => x.Answer).IsRequired().HasMaxLength(BotFaq.MaxAnswerLength);
            e.Property(x => x.Keywords).HasMaxLength(BotFaq.MaxKeywordsLength);
            e.Property(x => x.Audience).IsRequired().HasMaxLength(20);
            e.Property(x => x.Action).HasMaxLength(40);
        });

        modelBuilder.Entity<BotUnanswered>(e =>
        {
            e.ToTable("BotUnanswered");
            e.Property(x => x.Text).IsRequired().HasMaxLength(BotUnanswered.MaxTextLength);
            e.Property(x => x.Audience).IsRequired().HasMaxLength(20);
            e.HasIndex(x => x.AskedAt);
        });

        modelBuilder.Entity<BotAiUsage>(e =>
        {
            e.ToTable("BotAiUsage");
            e.Property(x => x.Model).IsRequired().HasMaxLength(60);
            e.Property(x => x.Error).HasMaxLength(HrmsApi.Services.AiErrors.MaxLength);
            e.HasIndex(x => new { x.UserId, x.AskedAt });
            e.HasIndex(x => x.AskedAt);
        });

        // ── Timetable, profile photos, class stories ──
        modelBuilder.Entity<TimetableSlot>(e =>
        {
            e.Property(x => x.Subject).IsRequired().HasMaxLength(100);
            e.Property(x => x.Notes).HasMaxLength(500);
            e.Property(x => x.ActiveFrom).HasColumnType("date");
            e.Property(x => x.RemovedOn).HasColumnType("date");
            e.HasIndex(x => new { x.ClassId, x.DayOfWeek, x.StartTime });
            e.HasIndex(x => x.TeacherEmployeeId);
            e.HasOne(x => x.Class).WithMany().HasForeignKey(x => x.ClassId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Teacher).WithMany().HasForeignKey(x => x.TeacherEmployeeId).OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<TimetableLog>(e =>
        {
            e.Property(x => x.Date).HasColumnType("date");
            e.Property(x => x.Note).IsRequired().HasMaxLength(1000);
            e.Property(x => x.UpdatedByName).IsRequired().HasMaxLength(150);
            e.Property(x => x.Subject).HasMaxLength(100);
            e.Property(x => x.TeacherName).HasMaxLength(150);
            e.HasIndex(x => new { x.SlotId, x.Date }).IsUnique();
            e.HasIndex(x => x.Date);
            e.HasOne(x => x.Slot).WithMany(s => s.Logs).HasForeignKey(x => x.SlotId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ProfilePhoto>(e =>
        {
            e.Property(x => x.ContentType).IsRequired().HasMaxLength(100);
            e.HasIndex(x => x.StudentId).IsUnique();
            e.HasIndex(x => x.ParentId).IsUnique();
            e.HasOne(x => x.Student).WithMany().HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Parent).WithMany().HasForeignKey(x => x.ParentId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Story>(e =>
        {
            e.Property(x => x.Caption).HasMaxLength(2000);
            e.Property(x => x.CreatedByName).IsRequired().HasMaxLength(150);
            e.HasIndex(x => new { x.ClassId, x.PublishedAt });
            e.HasIndex(x => x.CreatedAt);
            e.HasOne(x => x.Class).WithMany().HasForeignKey(x => x.ClassId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<StoryMedia>(e =>
        {
            e.Property(x => x.Kind).IsRequired().HasMaxLength(10);
            e.Property(x => x.FileName).IsRequired().HasMaxLength(255);
            e.Property(x => x.ContentType).IsRequired().HasMaxLength(100);
            e.Property(x => x.StoragePath).IsRequired().HasMaxLength(400);
            e.HasOne(x => x.Story).WithMany(s => s.Media).HasForeignKey(x => x.StoryId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Homework>(e =>
        {
            e.ToTable("Homework");
            e.Property(x => x.Date).HasColumnType("date");
            e.Property(x => x.DueDate).HasColumnType("date");
            e.Property(x => x.Subject).IsRequired().HasMaxLength(100);
            e.Property(x => x.Text).IsRequired().HasMaxLength(2000);
            e.Property(x => x.CreatedByName).IsRequired().HasMaxLength(150);
            e.HasIndex(x => new { x.ClassId, x.Date });
            e.HasIndex(x => x.Date);
            e.HasOne(x => x.Class).WithMany().HasForeignKey(x => x.ClassId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<HomeworkFile>(e =>
        {
            e.ToTable("HomeworkFiles");
            e.Property(x => x.FileName).IsRequired().HasMaxLength(255);
            e.Property(x => x.ContentType).IsRequired().HasMaxLength(100);
            e.Property(x => x.StoragePath).IsRequired().HasMaxLength(400);
            e.HasOne(x => x.Homework).WithMany(h => h.Files).HasForeignKey(x => x.HomeworkId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<HomeworkDone>(e =>
        {
            e.ToTable("HomeworkDone");
            e.HasKey(x => new { x.HomeworkId, x.StudentId });
            e.HasIndex(x => x.StudentId);
            e.HasOne(x => x.Homework).WithMany(h => h.Done).HasForeignKey(x => x.HomeworkId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Student).WithMany().HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Enquiry>(e =>
        {
            e.ToTable("Enquiries");
            e.Property(x => x.ParentName).IsRequired().HasMaxLength(150);
            e.Property(x => x.Relation).IsRequired().HasMaxLength(10);
            e.Property(x => x.Mobile).IsRequired().HasMaxLength(20);
            e.Property(x => x.ClassWanted).IsRequired().HasMaxLength(50);
            e.Property(x => x.ForYear).IsRequired().HasMaxLength(10);
            e.Property(x => x.ChildName).HasMaxLength(150);
            e.Property(x => x.DateOfBirth).HasColumnType("date");
            e.Property(x => x.PresentSchool).HasMaxLength(200);
            e.Property(x => x.Source).HasMaxLength(40);
            e.Property(x => x.Notes).HasMaxLength(1000);
            e.Property(x => x.Status).IsRequired().HasMaxLength(20);
            e.Property(x => x.Reason).HasMaxLength(40);
            e.Property(x => x.NextDate).HasColumnType("date");
            e.Property(x => x.EnquiredOn).HasColumnType("date");
            e.Property(x => x.HandledByName).HasMaxLength(150);
            e.Property(x => x.CreatedByName).IsRequired().HasMaxLength(150);
            e.Ignore(x => x.IsOpen);
            e.HasIndex(x => new { x.Status, x.NextDate });
            e.HasIndex(x => x.ForYear);
            e.HasIndex(x => x.Mobile);
            // The history stays when a login or the child's record is deleted
            e.HasOne(x => x.HandledBy).WithMany().HasForeignKey(x => x.HandledByUserId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne(x => x.Student).WithMany().HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<EnquiryFollowUp>(e =>
        {
            e.ToTable("EnquiryFollowUps");
            e.Property(x => x.Note).IsRequired().HasMaxLength(600);
            e.Property(x => x.Status).IsRequired().HasMaxLength(20);
            e.Property(x => x.NextDate).HasColumnType("date");
            e.Property(x => x.ByName).IsRequired().HasMaxLength(150);
            e.HasOne(x => x.Enquiry).WithMany(q => q.FollowUps).HasForeignKey(x => x.EnquiryId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<EnquiryStaff>(e =>
        {
            e.ToTable("EnquiryStaff");
            e.HasKey(x => x.UserId);
            e.Property(x => x.UserId).ValueGeneratedNever();
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });
        ConfigureTransport(modelBuilder);
        ConfigureDayBook(modelBuilder);
        ConfigureLibrary(modelBuilder);
        ConfigureStore(modelBuilder);
        ConfigureGate(modelBuilder);
    }

    private static void ConfigureTransport(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<TransportBus>(e =>
        {
            e.ToTable("TransportBuses");
            e.Property(x => x.Name).IsRequired().HasMaxLength(50);
            e.Property(x => x.Number).IsRequired().HasMaxLength(20);
            e.Property(x => x.Notes).HasMaxLength(500);
            e.Property(x => x.InsuranceUntil).HasColumnType("date");
            e.Property(x => x.FitnessUntil).HasColumnType("date");
            e.Property(x => x.PermitUntil).HasColumnType("date");
            e.Property(x => x.PollutionUntil).HasColumnType("date");
        });
        modelBuilder.Entity<TransportPerson>(e =>
        {
            e.ToTable("TransportPeople");
            e.Property(x => x.Role).IsRequired().HasMaxLength(10);
            e.Property(x => x.Name).IsRequired().HasMaxLength(150);
            e.Property(x => x.Mobile).IsRequired().HasMaxLength(20);
            e.Property(x => x.LicenceNo).HasMaxLength(30);
            e.Property(x => x.LicenceUntil).HasColumnType("date");
            e.HasOne(x => x.Employee).WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.SetNull);
        });
        modelBuilder.Entity<TransportRoute>(e =>
        {
            e.ToTable("TransportRoutes");
            e.Property(x => x.Name).IsRequired().HasMaxLength(100);
            e.Property(x => x.Notes).HasMaxLength(500);
            // The office gives the route another bus / person first (Restrict)
            e.HasOne(x => x.Bus).WithMany().HasForeignKey(x => x.BusId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Driver).WithMany().HasForeignKey(x => x.DriverId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Attendant).WithMany().HasForeignKey(x => x.AttendantId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<TransportStop>(e =>
        {
            e.ToTable("TransportStops");
            e.Property(x => x.Name).IsRequired().HasMaxLength(100);
            e.Property(x => x.PickupTime).HasMaxLength(5);
            e.Property(x => x.DropTime).HasMaxLength(5);
            e.Property(x => x.SlabName).HasMaxLength(100);
            e.HasOne(x => x.Route).WithMany(r => r.Stops).HasForeignKey(x => x.RouteId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<StudentTransport>(e =>
        {
            e.ToTable("StudentTransports");
            e.HasKey(x => x.StudentId);
            e.Property(x => x.StudentId).ValueGeneratedNever();
            e.Property(x => x.UpdatedByName).IsRequired().HasMaxLength(150);
            e.HasOne(x => x.Student).WithOne().HasForeignKey<StudentTransport>(x => x.StudentId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.MorningStop).WithMany().HasForeignKey(x => x.MorningStopId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.EveningStop).WithMany().HasForeignKey(x => x.EveningStopId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<TransportTrip>(e =>
        {
            e.ToTable("TransportTrips");
            e.Property(x => x.Date).HasColumnType("date");
            e.Property(x => x.Direction).IsRequired().HasMaxLength(10);
            e.Property(x => x.EndedByName).HasMaxLength(150);
            e.HasIndex(x => new { x.RouteId, x.Date, x.Direction }).IsUnique();   // two phones starting the same trip make one
            e.HasIndex(x => x.Date);
            e.HasOne(x => x.Route).WithMany().HasForeignKey(x => x.RouteId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<TransportTripChild>(e =>
        {
            e.ToTable("TransportTripChildren");
            e.Property(x => x.OnByName).IsRequired().HasMaxLength(150);
            e.Property(x => x.OffByName).HasMaxLength(150);
            e.HasIndex(x => new { x.TripId, x.StudentId }).IsUnique();
            e.HasOne(x => x.Trip).WithMany(t => t.Children).HasForeignKey(x => x.TripId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Student).WithMany().HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Cascade);
        });
    }

    private static void ConfigureLibrary(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<LibraryCategory>(e =>
        {
            e.ToTable("LibraryCategories");
            e.Property(x => x.Name).IsRequired().HasMaxLength(60);
            e.HasIndex(x => x.Name).IsUnique();
        });
        modelBuilder.Entity<LibraryBook>(e =>
        {
            e.ToTable("LibraryBooks");
            e.Property(x => x.Title).IsRequired().HasMaxLength(200);
            e.Property(x => x.Author).HasMaxLength(150);
            e.Property(x => x.Publisher).HasMaxLength(150);
            e.Property(x => x.Subject).HasMaxLength(60);
            e.Property(x => x.Language).HasMaxLength(30);
            e.Property(x => x.ClassLevel).HasMaxLength(40);
            e.Property(x => x.Isbn).HasMaxLength(20);
            e.Property(x => x.Price).HasPrecision(10, 2);
            e.Property(x => x.Shelf).HasMaxLength(40);
            e.HasIndex(x => x.Title);
            e.HasOne(x => x.Category).WithMany().HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.Restrict);   // used ones can only be switched off
        });
        modelBuilder.Entity<LibraryCopy>(e =>
        {
            e.ToTable("LibraryCopies");
            e.Property(x => x.AccessionNo).IsRequired().HasMaxLength(30);
            e.Property(x => x.Status).IsRequired().HasMaxLength(10).IsConcurrencyToken();
            e.Property(x => x.AddedOn).HasColumnType("date");
            e.Property(x => x.Note).HasMaxLength(300);
            // Also when the school has no branches (BranchId null)
            e.HasIndex(x => new { x.BranchId, x.AccessionNo }).IsUnique().HasFilter(null).AreNullsDistinct(false);
            e.HasOne(x => x.Book).WithMany(b => b.Copies).HasForeignKey(x => x.BookId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<LibraryLoan>(e =>
        {
            e.ToTable("LibraryLoans");
            e.Property(x => x.PersonName).IsRequired().HasMaxLength(150);
            e.Property(x => x.GivenOn).HasColumnType("date");
            e.Property(x => x.DueOn).HasColumnType("date");
            e.Property(x => x.ClosedOn).HasColumnType("date");
            e.Property(x => x.Outcome).HasMaxLength(10);
            e.Property(x => x.GivenByName).IsRequired().HasMaxLength(150);
            e.Property(x => x.ClosedByName).HasMaxLength(150);
            e.Property(x => x.Note).HasMaxLength(300);
            e.Property(x => x.Charge).HasPrecision(10, 2);
            // Two admins billing the same book at once: only the first one makes an invoice
            e.Property(x => x.ChargeStatus).HasMaxLength(10).IsConcurrencyToken();
            // A copy is with one person at a time
            e.HasIndex(x => x.CopyId).IsUnique().HasFilter("\"ClosedOn\" IS NULL");
            e.HasIndex(x => x.ClosedOn);
            e.HasIndex(x => x.InvoiceId);   // no FK: invoices have their own life
            e.HasOne(x => x.Copy).WithMany().HasForeignKey(x => x.CopyId).OnDelete(DeleteBehavior.Restrict);
            // The name stays when the child or staff member is removed (refused while they still have a book)
            e.HasOne(x => x.Student).WithMany().HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne(x => x.Employee).WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.SetNull);
        });
        modelBuilder.Entity<LibraryReservation>(e =>
        {
            e.ToTable("LibraryReservations");
            e.Property(x => x.PersonName).IsRequired().HasMaxLength(150);
            e.Property(x => x.Status).IsRequired().HasMaxLength(10);
            e.Property(x => x.ByName).IsRequired().HasMaxLength(150);
            e.HasIndex(x => new { x.BookId, x.Status });
            e.HasOne(x => x.Book).WithMany().HasForeignKey(x => x.BookId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Student).WithMany().HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Employee).WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<LibraryStockCheck>(e =>
        {
            e.ToTable("LibraryStockChecks");
            e.Property(x => x.StartedOn).HasColumnType("date");
            e.Property(x => x.FinishedOn).HasColumnType("date");
            e.Property(x => x.StartedBy).IsRequired().HasMaxLength(150);
            e.Property(x => x.FinishedBy).HasMaxLength(150);
        });
        modelBuilder.Entity<LibraryStockCopy>(e =>
        {
            e.ToTable("LibraryStockCopies");
            e.HasKey(x => new { x.CheckId, x.CopyId });
            e.HasOne(x => x.Check).WithMany(c => c.Copies).HasForeignKey(x => x.CheckId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Copy).WithMany().HasForeignKey(x => x.CopyId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<LibraryStaff>(e =>
        {
            e.ToTable("LibraryStaff");
            e.HasKey(x => x.UserId);
            e.Property(x => x.UserId).ValueGeneratedNever();
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });
    }

    private static void ConfigureGate(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<GateVisit>(e =>
        {
            e.ToTable("GateVisits");
            e.Property(x => x.PassNo).IsRequired().HasMaxLength(40);
            e.Property(x => x.Date).HasColumnType("date");
            // Two gates, or the gate and the person visited, at the same moment
            e.Property(x => x.Status).IsRequired().HasMaxLength(10).IsConcurrencyToken();
            e.Property(x => x.Name).IsRequired().HasMaxLength(100);
            e.Property(x => x.Phone).IsRequired().HasMaxLength(20);
            e.Property(x => x.From).HasMaxLength(100);
            e.Property(x => x.Purpose).IsRequired().HasMaxLength(30);
            e.Property(x => x.HostName).IsRequired().HasMaxLength(150);
            e.Property(x => x.StudentName).HasMaxLength(150);
            e.Property(x => x.VehicleNo).HasMaxLength(20);
            e.Property(x => x.CardNo).HasMaxLength(20);
            e.Property(x => x.Note).HasMaxLength(300);
            e.Property(x => x.PhotoPath).HasMaxLength(300);
            e.Property(x => x.ExpectedAt).HasMaxLength(5);
            e.Property(x => x.AnsweredByName).HasMaxLength(150);
            e.Property(x => x.Answer).HasMaxLength(300);
            e.Property(x => x.InByName).HasMaxLength(150);
            e.Property(x => x.OutByName).HasMaxLength(150);
            e.Property(x => x.ClientKey).HasMaxLength(40);
            e.Property(x => x.CreatedByName).IsRequired().HasMaxLength(150);
            e.HasIndex(x => x.PassNo).IsUnique();
            e.HasIndex(x => x.ClientKey).IsUnique();   // empty ones don't count
            e.HasIndex(x => x.Date);
            e.HasIndex(x => new { x.Phone, x.Date });
            // The names stay when the staff member or child is removed
            e.HasOne(x => x.Host).WithMany().HasForeignKey(x => x.HostEmployeeId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne(x => x.Student).WithMany().HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.SetNull);
        });
        modelBuilder.Entity<GatePass>(e =>
        {
            e.ToTable("GatePasses");
            e.Property(x => x.PassNo).IsRequired().HasMaxLength(40);
            e.Property(x => x.Date).HasColumnType("date");
            e.Property(x => x.Kind).IsRequired().HasMaxLength(10);
            e.Property(x => x.Status).IsRequired().HasMaxLength(10).IsConcurrencyToken();
            e.Property(x => x.PersonName).IsRequired().HasMaxLength(150);
            e.Property(x => x.ClassName).HasMaxLength(100);
            e.Property(x => x.Reason).IsRequired().HasMaxLength(300);
            e.Property(x => x.CollectorName).HasMaxLength(150);
            e.Property(x => x.CollectorPhone).HasMaxLength(20);
            e.Property(x => x.CollectorAs).HasMaxLength(60);
            e.Property(x => x.AllowedByName).HasMaxLength(150);
            e.Property(x => x.DecisionNote).HasMaxLength(200);
            e.Property(x => x.ReturnBy).HasMaxLength(5);
            e.Property(x => x.OutByName).HasMaxLength(150);
            e.Property(x => x.BackByName).HasMaxLength(150);
            e.Property(x => x.ClientKey).HasMaxLength(40);
            e.Property(x => x.CreatedByName).IsRequired().HasMaxLength(150);
            e.HasIndex(x => x.PassNo).IsUnique();
            e.HasIndex(x => x.ClientKey).IsUnique();
            e.HasIndex(x => x.Date);
            e.HasOne(x => x.Student).WithMany().HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne(x => x.Employee).WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.SetNull);
        });
        modelBuilder.Entity<GateBlock>(e =>
        {
            e.ToTable("GateBlocks");
            e.Property(x => x.Name).IsRequired().HasMaxLength(100);
            e.Property(x => x.Phone).IsRequired().HasMaxLength(20);
            e.Property(x => x.Reason).IsRequired().HasMaxLength(300);
            e.Property(x => x.CreatedByName).IsRequired().HasMaxLength(150);
            e.Property(x => x.LiftedByName).HasMaxLength(150);
            e.HasIndex(x => x.Phone);
        });
        modelBuilder.Entity<GateStaff>(e =>
        {
            e.ToTable("GateStaff");
            e.HasKey(x => x.UserId);
            e.Property(x => x.UserId).ValueGeneratedNever();
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });
    }

    private static void ConfigureStore(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<StoreItem>(e =>
        {
            e.ToTable("StoreItems");
            e.Property(x => x.Name).IsRequired().HasMaxLength(100);
            e.Property(x => x.Category).IsRequired().HasMaxLength(20);
            e.Property(x => x.Price).HasPrecision(10, 2);
            e.HasIndex(x => new { x.BranchId, x.Name });
        });
        modelBuilder.Entity<StoreSize>(e =>
        {
            e.ToTable("StoreSizes");
            e.Property(x => x.Size).IsRequired().HasMaxLength(30);
            e.Property(x => x.Price).HasPrecision(10, 2);
            e.Property(x => x.Cost).HasPrecision(12, 4);
            // Two sales of the last one: the second is worked out again and finds none left
            e.Property(x => x.Stock).IsConcurrencyToken();
            e.HasIndex(x => new { x.ItemId, x.Size }).IsUnique();
            e.HasOne(x => x.Item).WithMany(i => i.Sizes).HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<StoreSet>(e =>
        {
            e.ToTable("StoreSets");
            e.Property(x => x.Name).IsRequired().HasMaxLength(100);
        });
        modelBuilder.Entity<StoreSetLine>(e =>
        {
            e.ToTable("StoreSetLines");
            e.HasOne(x => x.Set).WithMany(s => s.Lines).HasForeignKey(x => x.SetId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Item).WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Size).WithMany().HasForeignKey(x => x.SizeId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<StoreSetClass>(e =>
        {
            e.ToTable("StoreSetClasses");
            e.HasKey(x => new { x.SetId, x.ClassId });
            e.HasOne(x => x.Set).WithMany(s => s.Classes).HasForeignKey(x => x.SetId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Class).WithMany().HasForeignKey(x => x.ClassId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<StoreSale>(e =>
        {
            e.ToTable("StoreSales");
            e.Property(x => x.SaleNo).IsRequired().HasMaxLength(40);
            e.Property(x => x.Date).HasColumnType("date");
            e.Property(x => x.PersonName).IsRequired().HasMaxLength(150);
            e.Property(x => x.ClassName).HasMaxLength(100);
            e.Property(x => x.Total).HasPrecision(12, 2);
            e.Property(x => x.Note).HasMaxLength(300);
            e.Property(x => x.Status).IsRequired().HasMaxLength(10);
            e.Property(x => x.CancelReason).HasMaxLength(300);
            e.Property(x => x.CancelledByName).HasMaxLength(150);
            e.Property(x => x.Version).IsConcurrencyToken();
            e.Property(x => x.ClientKey).HasMaxLength(40);
            e.Property(x => x.CreatedByName).IsRequired().HasMaxLength(150);
            e.HasIndex(x => x.SaleNo).IsUnique();
            e.HasIndex(x => x.ClientKey).IsUnique();   // empty ones don't count
            e.HasIndex(x => x.Date);
            // The name stays when the child or staff member is removed
            e.HasOne(x => x.Student).WithMany().HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne(x => x.Employee).WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne(x => x.Invoice).WithMany().HasForeignKey(x => x.InvoiceId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<StoreSaleLine>(e =>
        {
            e.ToTable("StoreSaleLines");
            e.Property(x => x.ItemName).IsRequired().HasMaxLength(140);
            e.Property(x => x.Price).HasPrecision(10, 2);
            e.Property(x => x.FullPrice).HasPrecision(10, 2);
            e.Property(x => x.Cost).HasPrecision(12, 4);
            e.Property(x => x.Date).HasColumnType("date");
            e.Property(x => x.ByName).IsRequired().HasMaxLength(150);
            e.Ignore(x => x.Amount);
            e.HasIndex(x => x.Date);
            e.HasIndex(x => x.Waiting).HasFilter("\"Waiting\" > 0");
            e.HasOne(x => x.Sale).WithMany(s => s.Lines).HasForeignKey(x => x.SaleId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Size).WithMany().HasForeignKey(x => x.SizeId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.ReturnOf).WithMany().HasForeignKey(x => x.ReturnOfId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<StorePayment>(e =>
        {
            e.ToTable("StorePayments");
            e.Property(x => x.Date).HasColumnType("date");
            e.Property(x => x.Amount).HasPrecision(12, 2);
            e.Property(x => x.Method).IsRequired().HasMaxLength(30);
            e.Property(x => x.Reference).HasMaxLength(100);
            e.Property(x => x.Status).IsRequired().HasMaxLength(10);
            e.Property(x => x.ByName).IsRequired().HasMaxLength(150);
            e.HasIndex(x => x.Date);
            e.HasOne(x => x.Sale).WithMany(s => s.Payments).HasForeignKey(x => x.SaleId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<StorePurchase>(e =>
        {
            e.ToTable("StorePurchases");
            e.Property(x => x.Date).HasColumnType("date");
            e.Property(x => x.Supplier).IsRequired().HasMaxLength(150);
            e.Property(x => x.BillNo).HasMaxLength(50);
            e.Property(x => x.Total).HasPrecision(12, 2);
            e.Property(x => x.Note).HasMaxLength(300);
            e.Property(x => x.FileName).HasMaxLength(200);
            e.Property(x => x.FileType).HasMaxLength(100);
            e.Property(x => x.StoragePath).HasMaxLength(300);
            e.Property(x => x.Status).IsRequired().HasMaxLength(10).IsConcurrencyToken();
            e.Property(x => x.CancelReason).HasMaxLength(300);
            e.Property(x => x.CancelledByName).HasMaxLength(150);
            e.Property(x => x.CreatedByName).IsRequired().HasMaxLength(150);
            e.HasIndex(x => x.Date);
            e.HasOne(x => x.Expense).WithMany().HasForeignKey(x => x.ExpenseId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<StorePurchaseLine>(e =>
        {
            e.ToTable("StorePurchaseLines");
            e.Property(x => x.Cost).HasPrecision(10, 2);
            e.HasOne(x => x.Purchase).WithMany(p => p.Lines).HasForeignKey(x => x.PurchaseId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Size).WithMany().HasForeignKey(x => x.SizeId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<StoreMove>(e =>
        {
            e.ToTable("StoreMoves");
            e.Property(x => x.Date).HasColumnType("date");
            e.Property(x => x.Kind).IsRequired().HasMaxLength(10);
            e.Property(x => x.Cost).HasPrecision(12, 4);
            e.Property(x => x.Party).HasMaxLength(150);
            e.Property(x => x.Note).HasMaxLength(300);
            e.Property(x => x.ByName).IsRequired().HasMaxLength(150);
            e.HasIndex(x => new { x.SizeId, x.Id });
            e.HasIndex(x => new { x.Kind, x.Date });
            e.HasOne(x => x.Size).WithMany().HasForeignKey(x => x.SizeId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Sale).WithMany().HasForeignKey(x => x.SaleId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Purchase).WithMany().HasForeignKey(x => x.PurchaseId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<StoreStaff>(e =>
        {
            e.ToTable("StoreStaff");
            e.HasKey(x => x.UserId);
            e.Property(x => x.UserId).ValueGeneratedNever();
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });
    }

    private static void ConfigureDayBook(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<MoneyType>(e =>
        {
            e.ToTable("MoneyTypes");
            e.Property(x => x.Kind).IsRequired().HasMaxLength(10);
            e.Property(x => x.Name).IsRequired().HasMaxLength(60);
            e.HasIndex(x => new { x.Kind, x.Name }).IsUnique();
        });
        modelBuilder.Entity<MoneyEntry>(e =>
        {
            e.ToTable("MoneyEntries");
            e.Property(x => x.Kind).IsRequired().HasMaxLength(10);
            e.Property(x => x.VoucherNo).IsRequired().HasMaxLength(30);
            e.Property(x => x.Date).HasColumnType("date");
            e.Property(x => x.Amount).HasPrecision(12, 2);
            e.Property(x => x.Party).HasMaxLength(150);
            e.Property(x => x.Method).IsRequired().HasMaxLength(20);
            e.Property(x => x.Reference).HasMaxLength(100);
            e.Property(x => x.Note).HasMaxLength(500);
            e.Property(x => x.FileName).HasMaxLength(255);
            e.Property(x => x.FileType).HasMaxLength(50);
            e.Property(x => x.StoragePath).HasMaxLength(400);
            e.Property(x => x.Status).IsRequired().HasMaxLength(10);
            e.Property(x => x.CancelReason).HasMaxLength(300);
            e.Property(x => x.CancelledByName).HasMaxLength(150);
            e.Property(x => x.CreatedByName).IsRequired().HasMaxLength(150);
            e.HasIndex(x => x.VoucherNo).IsUnique();
            e.HasIndex(x => x.Date);
            // Used types and buses can only be switched off
            e.HasOne(x => x.Type).WithMany().HasForeignKey(x => x.TypeId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Bus).WithMany().HasForeignKey(x => x.BusId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<ExpenseStaff>(e =>
        {
            e.ToTable("ExpenseStaff");
            e.HasKey(x => x.UserId);
            e.Property(x => x.UserId).ValueGeneratedNever();
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<DayBookStart>(e =>
        {
            e.ToTable("DayBookStarts");
            e.Property(x => x.StartDate).HasColumnType("date");
            e.Property(x => x.OpeningCash).HasPrecision(12, 2);
            e.Property(x => x.SetByName).IsRequired().HasMaxLength(150);
        });
        modelBuilder.Entity<DayBookLine>(e =>
        {
            e.ToTable("DayBookLines");
            e.Property(x => x.Date).HasColumnType("date");
            e.Property(x => x.ForDate).HasColumnType("date");
            e.Property(x => x.Kind).IsRequired().HasMaxLength(10);
            e.Property(x => x.SourceKey).IsRequired().HasMaxLength(60);
            e.Property(x => x.Amount).HasPrecision(12, 2);
            e.Property(x => x.Method).IsRequired().HasMaxLength(20);
            e.Property(x => x.Title).IsRequired().HasMaxLength(200);
            e.Property(x => x.RefNo).HasMaxLength(40);
            e.Property(x => x.ByName).IsRequired().HasMaxLength(150);
            e.HasIndex(x => new { x.SourceKey, x.Seq }).IsUnique();   // two servers writing at once make one line
            e.HasIndex(x => x.Date);
        });
        modelBuilder.Entity<DayBookClose>(e =>
        {
            e.ToTable("DayBookCloses");
            e.Property(x => x.Date).HasColumnType("date");
            e.Property(x => x.ExpectedCash).HasPrecision(12, 2);
            e.Property(x => x.CountedCash).HasPrecision(12, 2);
            e.Property(x => x.Difference).HasPrecision(12, 2);
            e.Property(x => x.Reason).HasMaxLength(300);
            e.Property(x => x.ClosedByName).IsRequired().HasMaxLength(150);
            e.Property(x => x.ReopenedByName).HasMaxLength(150);
            e.Property(x => x.ReopenReason).HasMaxLength(300);
            e.HasIndex(x => x.Date);
        });
    }

    private static void ConfigureExams(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Subject>(e =>
        {
            e.ToTable("Subjects");
            e.Property(x => x.Name).IsRequired().HasMaxLength(60);
            e.Property(x => x.Code).HasMaxLength(10);
            e.HasIndex(x => x.Name).IsUnique();
        });

        modelBuilder.Entity<ClassSubject>(e =>
        {
            e.ToTable("ClassSubjects");
            e.HasKey(x => new { x.ClassId, x.SubjectId });
            e.HasOne(x => x.Class).WithMany().HasForeignKey(x => x.ClassId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Subject).WithMany(s => s.Classes).HasForeignKey(x => x.SubjectId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Exam>(e =>
        {
            e.ToTable("Exams");
            e.Property(x => x.Name).IsRequired().HasMaxLength(40);
            e.Property(x => x.Kind).IsRequired().HasMaxLength(20);
            e.Property(x => x.MaxMarks).HasPrecision(6, 2);
            e.Property(x => x.WeightPercent).HasPrecision(5, 2);
            e.Property(x => x.StartDate).HasColumnType("date");
            e.Property(x => x.EndDate).HasColumnType("date");
            e.Property(x => x.Centre).HasMaxLength(120);
            e.Property(x => x.Instructions).HasMaxLength(1500);
            e.HasIndex(x => new { x.AcademicYearId, x.Name }).IsUnique();
            e.HasOne(x => x.AcademicYear).WithMany().HasForeignKey(x => x.AcademicYearId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ExamClass>(e =>
        {
            e.ToTable("ExamClasses");
            e.HasKey(x => new { x.ExamId, x.ClassId });
            e.HasOne(x => x.Exam).WithMany(x => x.Classes).HasForeignKey(x => x.ExamId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Class).WithMany().HasForeignKey(x => x.ClassId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ExamMark>(e =>
        {
            e.ToTable("ExamMarks");
            e.Property(x => x.Marks).HasPrecision(6, 2);
            e.Property(x => x.Internal).HasPrecision(6, 2);
            e.Property(x => x.Written).HasPrecision(6, 2);
            e.Property(x => x.EnteredBy).IsRequired().HasMaxLength(150);
            e.HasIndex(x => new { x.ExamId, x.StudentId, x.SubjectId }).IsUnique();
            e.HasIndex(x => x.StudentId);
            e.HasOne(x => x.Exam).WithMany().HasForeignKey(x => x.ExamId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Student).WithMany().HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Cascade);
            // A subject with marks can't be deleted (SubjectsController); no second cascade path for SQL Server
            e.HasOne(x => x.Subject).WithMany().HasForeignKey(x => x.SubjectId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ExamRemark>(e =>
        {
            e.ToTable("ExamRemarks");
            e.HasKey(x => new { x.ExamId, x.StudentId });
            e.Property(x => x.Remark).IsRequired().HasMaxLength(300);
            e.HasOne(x => x.Exam).WithMany().HasForeignKey(x => x.ExamId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Student).WithMany().HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ExamAttendance>(e =>
        {
            e.ToTable("ExamAttendances");
            e.HasKey(x => new { x.ExamId, x.StudentId });
            e.Property(x => x.EnteredBy).IsRequired().HasMaxLength(150);
            e.HasOne(x => x.Exam).WithMany().HasForeignKey(x => x.ExamId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Student).WithMany().HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ExamPublication>(e =>
        {
            e.ToTable("ExamPublications");
            e.HasKey(x => new { x.ExamId, x.ClassId });
            e.Property(x => x.PublishedByName).IsRequired().HasMaxLength(150);
            e.HasOne(x => x.Exam).WithMany().HasForeignKey(x => x.ExamId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Class).WithMany().HasForeignKey(x => x.ClassId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ExamFeeWaiver>(e =>
        {
            e.ToTable("ExamFeeWaivers");
            e.HasKey(x => new { x.ExamId, x.StudentId });
            e.Property(x => x.AllowedByName).IsRequired().HasMaxLength(150);
            e.HasOne(x => x.Exam).WithMany().HasForeignKey(x => x.ExamId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Student).WithMany().HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ExamArea>(e =>
        {
            e.ToTable("ExamAreas");
            e.Property(x => x.Name).IsRequired().HasMaxLength(60);
        });

        modelBuilder.Entity<ExamAreaGrade>(e =>
        {
            e.ToTable("ExamAreaGrades");
            e.HasKey(x => new { x.ExamId, x.StudentId, x.AreaId });
            e.Property(x => x.Grade).IsRequired().HasMaxLength(5);
            e.Property(x => x.EnteredBy).IsRequired().HasMaxLength(150);
            e.HasOne(x => x.Exam).WithMany().HasForeignKey(x => x.ExamId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Student).WithMany().HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Cascade);
            // An area with grades can only be switched off (ExamsController.Structure)
            e.HasOne(x => x.Area).WithMany().HasForeignKey(x => x.AreaId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<GradeBand>(e =>
        {
            e.ToTable("GradeBands");
            e.Property(x => x.Grade).IsRequired().HasMaxLength(5);
            e.Property(x => x.MinPercent).HasPrecision(5, 2);
            e.Property(x => x.GradePoint).HasPrecision(4, 1);
            e.Property(x => x.Remark).HasMaxLength(40);
        });

        modelBuilder.Entity<ExamSchedule>(e =>
        {
            e.ToTable("ExamSchedules");
            e.Property(x => x.Date).HasColumnType("date");
            e.HasIndex(x => new { x.ExamId, x.ClassId, x.SubjectId }).IsUnique();
            e.HasOne(x => x.Exam).WithMany().HasForeignKey(x => x.ExamId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Class).WithMany().HasForeignKey(x => x.ClassId).OnDelete(DeleteBehavior.Cascade);
            // Deleting a subject removes its date sheet rows first (ExamsController); no second cascade path for SQL Server
            e.HasOne(x => x.Subject).WithMany().HasForeignKey(x => x.SubjectId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<HallTicketIssue>(e =>
        {
            e.ToTable("HallTicketIssues");
            e.Property(x => x.Code).IsRequired().HasMaxLength(12);
            e.Property(x => x.IssuedByName).IsRequired().HasMaxLength(150);
            e.HasIndex(x => new { x.ExamId, x.StudentId }).IsUnique();
            e.HasIndex(x => x.StudentId);
            e.HasOne(x => x.Exam).WithMany().HasForeignKey(x => x.ExamId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Student).WithMany().HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Cascade);
        });
    }

    private static void ConfigureAdmission(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<AcademicYear>(e =>
        {
            e.ToTable("AcademicYears");
            e.Property(x => x.Name).IsRequired().HasMaxLength(20);
            e.Property(x => x.StartDate).HasColumnType("date");
            e.Property(x => x.EndDate).HasColumnType("date");
            e.HasIndex(x => x.Name).IsUnique();
        });

        modelBuilder.Entity<StudentEnrolment>(e =>
        {
            e.ToTable("StudentEnrolments");
            e.Property(x => x.Status).IsRequired().HasMaxLength(20);
            e.HasIndex(x => new { x.StudentId, x.AcademicYearId }).IsUnique();
            e.HasIndex(x => new { x.AcademicYearId, x.ClassId });
            e.HasOne(x => x.Student).WithMany().HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.AcademicYear).WithMany(y => y.Enrolments).HasForeignKey(x => x.AcademicYearId).OnDelete(DeleteBehavior.Cascade);
            // A deleted class leaves the year's record without a class (SchoolController.DeleteClass clears
            // it first; no database cascade: SQL Server refuses a second path from classes via students)
            e.HasOne(x => x.Class).WithMany().HasForeignKey(x => x.ClassId).OnDelete(DeleteBehavior.ClientSetNull);
        });

        modelBuilder.Entity<StudentAdmission>(e =>
        {
            e.ToTable("StudentAdmissions");
            e.HasKey(x => x.StudentId);
            e.Property(x => x.BloodGroup).HasMaxLength(5);
            e.Property(x => x.Religion).HasMaxLength(30);
            e.Property(x => x.Category).HasMaxLength(10);
            e.Property(x => x.SubCaste).HasMaxLength(60);
            e.Property(x => x.MotherTongue).HasMaxLength(30);
            e.Property(x => x.Nationality).HasMaxLength(30);
            e.Property(x => x.Cwsn).HasMaxLength(60);
            e.Property(x => x.IdentificationMark1).HasMaxLength(150);
            e.Property(x => x.IdentificationMark2).HasMaxLength(150);
            e.Property(x => x.AadhaarEncrypted).HasMaxLength(200);
            e.Property(x => x.AadhaarLast4).HasMaxLength(4);
            e.Property(x => x.Pen).HasMaxLength(11);
            e.Property(x => x.ApaarId).HasMaxLength(12);
            e.Property(x => x.ChildInfoId).HasMaxLength(20);
            e.Property(x => x.AdmittedClass).HasMaxLength(50);
            e.Property(x => x.PreviousSchool).HasMaxLength(200);
            e.Property(x => x.PreviousClass).HasMaxLength(50);
            e.Property(x => x.PreviousTcNo).HasMaxLength(30);
            e.Property(x => x.PreviousTcDate).HasColumnType("date");
            e.Property(x => x.AddressLine).HasMaxLength(250);
            e.Property(x => x.Village).HasMaxLength(100);
            e.Property(x => x.Mandal).HasMaxLength(100);
            e.Property(x => x.District).HasMaxLength(100);
            e.Property(x => x.State).HasMaxLength(60);
            e.Property(x => x.PinCode).HasMaxLength(6);
            e.Property(x => x.LeftOn).HasColumnType("date");
            e.Property(x => x.LeavingReason).HasMaxLength(200);
            e.HasIndex(x => x.Pen);
            e.HasIndex(x => x.ApaarId);
            e.HasOne(x => x.Student).WithOne().HasForeignKey<StudentAdmission>(x => x.StudentId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<StudentDocument>(e =>
        {
            e.ToTable("StudentDocuments");
            e.Property(x => x.DocType).IsRequired().HasMaxLength(50);
            e.Property(x => x.FileName).IsRequired().HasMaxLength(255);
            e.Property(x => x.ContentType).IsRequired().HasMaxLength(100);
            e.Property(x => x.StoragePath).IsRequired().HasMaxLength(400);
            e.Property(x => x.UploadedBy).IsRequired().HasMaxLength(150);
            e.HasIndex(x => x.StudentId);
            e.HasOne(x => x.Student).WithMany().HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<TransferCertificate>(e =>
        {
            e.ToTable("TransferCertificates");
            e.Property(x => x.TcNo).IsRequired().HasMaxLength(30);
            e.Property(x => x.IssueDate).HasColumnType("date");
            e.Property(x => x.LeavingDate).HasColumnType("date");
            e.Property(x => x.ClassAtLeaving).IsRequired().HasMaxLength(50);
            e.Property(x => x.Promotion).IsRequired().HasMaxLength(100);
            e.Property(x => x.Concession).HasMaxLength(100);
            e.Property(x => x.Conduct).IsRequired().HasMaxLength(60);
            e.Property(x => x.Reason).IsRequired().HasMaxLength(200);
            e.Property(x => x.Remarks).HasMaxLength(300);
            e.Property(x => x.CancelReason).HasMaxLength(200);
            e.Property(x => x.CreatedBy).IsRequired().HasMaxLength(150);
            e.HasIndex(x => x.TcNo).IsUnique();
            e.HasIndex(x => x.StudentId);
            // A child with a TC can't be deleted (SchoolController.DeleteStudent): the register keeps it
            e.HasOne(x => x.Student).WithMany().HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<CertificateKind>(e =>
        {
            e.ToTable("CertificateKinds");
            e.Property(x => x.Type).IsRequired().HasMaxLength(20);
            e.Property(x => x.Name).IsRequired().HasMaxLength(60);
            e.Property(x => x.Title).HasMaxLength(80);
            e.Property(x => x.Body).HasMaxLength(800);
            e.Property(x => x.SignLeft).HasMaxLength(40);
            e.Property(x => x.NumberPattern).IsRequired().HasMaxLength(30);
            e.Property(x => x.StartYear).HasMaxLength(20);
            e.Ignore(x => x.IsOwn);
            e.HasIndex(x => x.Type).IsUnique();
        });

        modelBuilder.Entity<IssuedCertificate>(e =>
        {
            e.ToTable("IssuedCertificates");
            e.Property(x => x.Type).IsRequired().HasMaxLength(20);
            e.Property(x => x.Number).IsRequired().HasMaxLength(40);
            e.Property(x => x.YearName).IsRequired().HasMaxLength(20);
            e.Property(x => x.IssueDate).HasColumnType("date");
            e.Property(x => x.ClassName).HasMaxLength(100);
            e.Property(x => x.Purpose).HasMaxLength(150);
            e.Property(x => x.Details).IsRequired();
            e.Property(x => x.CancelReason).HasMaxLength(200);
            e.Property(x => x.CreatedBy).IsRequired().HasMaxLength(150);
            e.HasIndex(x => new { x.Type, x.YearName, x.Seq }).IsUnique();
            e.HasIndex(x => x.StudentId);
            e.HasOne(x => x.Student).WithMany().HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Restrict);
        });
    }

    private static void ConfigureSchoolFees(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<CompanySettings>().Property(x => x.SiblingDiscountPercent).HasPrecision(5, 2);
        modelBuilder.Entity<CompanySettings>().Property(x => x.OnlinePaymentMinAmount).HasPrecision(12, 2);
        modelBuilder.Entity<CompanySettings>().Property(x => x.ExpenseNotifyFrom).HasPrecision(12, 2);
        modelBuilder.Entity<CompanySettings>().Property(x => x.WhatsAppLanguage).HasDefaultValue("en");
        modelBuilder.Entity<CompanySettings>().Property(x => x.ExamPassPercent).HasPrecision(5, 2);

        // Price lists (one per academic year): sessions with hours and monthly fee, other charges
        modelBuilder.Entity<FeePriceList>(e =>
        {
            e.ToTable("FeePriceLists");
            e.Property(x => x.Name).IsRequired().HasMaxLength(50);
            e.Property(x => x.EffectiveFrom).HasColumnType("date");
            e.Property(x => x.TwiceAYearMonths).IsRequired().HasMaxLength(40);
            e.Property(x => x.Terms).HasMaxLength(2000);
            e.HasIndex(x => x.EffectiveFrom).IsUnique();
        });
        modelBuilder.Entity<FeePriceSession>(e =>
        {
            e.ToTable("FeePriceSessions");
            e.Property(x => x.SessionType).IsRequired().HasMaxLength(20);
            e.Property(x => x.Start).IsRequired().HasMaxLength(5);
            e.Property(x => x.End).IsRequired().HasMaxLength(5);
            e.Property(x => x.MealsIncluded).HasMaxLength(200);
            e.Property(x => x.MonthlyFee).HasPrecision(12, 2);
            e.HasIndex(x => new { x.PriceListId, x.SessionType }).IsUnique();
            e.HasOne(x => x.PriceList).WithMany(p => p.Sessions).HasForeignKey(x => x.PriceListId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<FeePriceCharge>(e =>
        {
            e.ToTable("FeePriceCharges");
            e.Property(x => x.Name).IsRequired().HasMaxLength(100);
            e.Property(x => x.Kind).IsRequired().HasMaxLength(20);
            e.Property(x => x.SessionType).HasMaxLength(20);
            e.Property(x => x.Amount).HasPrecision(12, 2);
            e.HasOne(x => x.PriceList).WithMany(p => p.Charges).HasForeignKey(x => x.PriceListId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<StudentDeposit>(e =>
        {
            e.ToTable("StudentDeposits");
            e.Property(x => x.Description).IsRequired().HasMaxLength(100);
            e.Property(x => x.Status).IsRequired().HasMaxLength(20);
            e.Property(x => x.Amount).HasPrecision(12, 2);
            e.Property(x => x.SettledByName).HasMaxLength(150);
            e.Property(x => x.RefundMethod).HasMaxLength(20);
            e.Property(x => x.RefundedOn).HasColumnType("date");
            e.Property(x => x.Note).HasMaxLength(300);
            e.HasIndex(x => new { x.StudentId, x.Status });
            e.HasOne(x => x.Student).WithMany().HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Cascade);
        });

        // Fee Collection (India)
        modelBuilder.Entity<FeeReceipt>(e =>
        {
            e.ToTable("FeeReceipts");
            e.Property(x => x.ReceiptNo).IsRequired().HasMaxLength(30);
            e.Property(x => x.FamilyReceiptNo).HasMaxLength(30);
            e.HasIndex(x => x.FamilyReceiptNo);
            e.Property(x => x.PaidOn).HasColumnType("date");
            e.Property(x => x.AmountReceived).HasPrecision(12, 2);
            e.Property(x => x.AdvanceUsed).HasPrecision(12, 2);
            e.Property(x => x.AdvanceAdded).HasPrecision(12, 2);
            e.Property(x => x.AdvanceMethods).HasMaxLength(200);
            e.Property(x => x.Methods).IsRequired().HasMaxLength(300);
            e.Property(x => x.Note).HasMaxLength(300);
            e.Property(x => x.Status).IsRequired().HasMaxLength(20);
            e.Property(x => x.CancelReason).HasMaxLength(300);
            e.Property(x => x.CancelledByName).HasMaxLength(150);
            e.Property(x => x.RecordedByName).IsRequired().HasMaxLength(150);
            e.HasIndex(x => x.ReceiptNo).IsUnique();
            e.HasIndex(x => new { x.StudentId, x.PaidOn });
            e.HasIndex(x => x.PaidOn);
            // Receipts are financial records: a child with receipts can't be deleted (mark inactive instead)
            e.HasOne(x => x.Student).WithMany().HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Payments).WithOne().HasForeignKey(p => p.FeeReceiptId).OnDelete(DeleteBehavior.SetNull);
        });
        // Cheques for fees, waiting for the bank (India)
        modelBuilder.Entity<FeeCheque>(e =>
        {
            e.ToTable("FeeCheques");
            e.Property(x => x.SlipNo).IsRequired().HasMaxLength(30);
            e.HasIndex(x => x.SlipNo).IsUnique();
            e.Property(x => x.StudentIds).IsRequired().HasMaxLength(200);
            e.Property(x => x.InvoiceIds).IsRequired().HasMaxLength(2000);
            e.Property(x => x.Amount).HasPrecision(12, 2);
            e.Property(x => x.ChequeNo).IsRequired().HasMaxLength(10);
            e.Property(x => x.BankName).HasMaxLength(100);
            e.Property(x => x.ChequeDate).HasColumnType("date");
            e.Property(x => x.ReceivedOn).HasColumnType("date");
            e.Property(x => x.DecidedOn).HasColumnType("date");
            e.Property(x => x.Note).HasMaxLength(300);
            e.Property(x => x.Status).IsRequired().HasMaxLength(20).IsConcurrencyToken();
            e.Property(x => x.Reason).HasMaxLength(300);
            e.Property(x => x.ReceiptNo).HasMaxLength(30);
            e.Property(x => x.CreatedByName).IsRequired().HasMaxLength(150);
            e.Property(x => x.DecidedByName).HasMaxLength(150);
            e.HasIndex(x => new { x.Status, x.ReceivedOn });
            // The same cheque waits only once, also when it is saved twice at the same moment
            e.HasIndex(x => new { x.StudentId, x.ChequeNo }).IsUnique().HasFilter("\"Status\" = 'Pending'");
            e.HasOne(x => x.Student).WithMany().HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.FeeReceipt).WithMany().HasForeignKey(x => x.FeeReceiptId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<StudentCredit>(e =>
        {
            e.ToTable("StudentCredits");
            e.Property(x => x.Amount).HasPrecision(12, 2);
            e.Property(x => x.Description).IsRequired().HasMaxLength(200);
            e.Property(x => x.CreatedByName).IsRequired().HasMaxLength(150);
            e.HasIndex(x => x.StudentId);
            e.HasOne(x => x.Student).WithMany().HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Restrict);
        });

        // Online fee payments (India, Razorpay)
        modelBuilder.Entity<OnlinePayment>(e =>
        {
            e.ToTable("OnlinePayments");
            e.Property(x => x.StudentIds).IsRequired().HasMaxLength(200);
            e.Property(x => x.InvoiceIds).IsRequired().HasMaxLength(1000);
            e.Property(x => x.Amount).HasPrecision(12, 2);
            e.Property(x => x.Currency).IsRequired().HasMaxLength(3);
            e.Property(x => x.Provider).IsRequired().HasMaxLength(20);
            e.Property(x => x.OrderId).IsRequired().HasMaxLength(50);
            e.Property(x => x.PaymentId).HasMaxLength(50);
            e.Property(x => x.Method).HasMaxLength(20);
            e.Property(x => x.MethodDetail).HasMaxLength(100);
            e.Property(x => x.Status).IsRequired().HasMaxLength(20);
            e.Property(x => x.Error).HasMaxLength(500);
            e.Property(x => x.ReceiptNo).HasMaxLength(30);
            e.Property(x => x.FamilyReceiptNo).HasMaxLength(30);
            e.Property(x => x.CreatedByName).IsRequired().HasMaxLength(150);
            e.Property(x => x.RefundId).HasMaxLength(50);
            e.Property(x => x.RefundReason).HasMaxLength(300);
            e.Property(x => x.RefundedByName).HasMaxLength(150);
            e.Ignore(x => x.InvoiceIdList);
            e.Ignore(x => x.StudentIdList);
            e.HasIndex(x => x.OrderId).IsUnique();
            // A Razorpay payment is recorded once only
            e.HasIndex(x => x.PaymentId).IsUnique();
            e.HasIndex(x => new { x.Status, x.CreatedAt });
            e.HasIndex(x => x.StudentId);
            e.HasOne(x => x.Student).WithMany().HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Restrict);
        });

        // SMS to parents (India, MSG91): when WhatsApp can't deliver, or as well
        modelBuilder.Entity<SmsMessage>(e =>
        {
            e.ToTable("SmsMessages");
            e.Property(x => x.ParentName).IsRequired().HasMaxLength(150);
            e.Property(x => x.Phone).IsRequired().HasMaxLength(20);
            e.Property(x => x.Kind).IsRequired().HasMaxLength(20);
            e.Property(x => x.TemplateId).IsRequired().HasMaxLength(50);
            e.Property(x => x.Variables).IsRequired().HasMaxLength(2000);
            e.Property(x => x.Preview).IsRequired().HasMaxLength(1000);
            e.Property(x => x.Reference).HasMaxLength(60);
            e.Property(x => x.Why).IsRequired().HasMaxLength(20);
            e.Property(x => x.Status).IsRequired().HasMaxLength(20);
            e.Property(x => x.ProviderRequestId).HasMaxLength(200);
            e.Property(x => x.Error).HasMaxLength(500);
            e.Property(x => x.CreatedByName).IsRequired().HasMaxLength(150);
            e.HasIndex(x => new { x.Status, x.NextTryAt });
            e.HasIndex(x => x.CreatedAt);
            e.HasIndex(x => x.StudentId);
            e.HasIndex(x => x.WhatsAppMessageId);
            e.HasOne(x => x.Student).WithMany().HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Cascade);
        });

        // WhatsApp messages to parents (India)
        modelBuilder.Entity<WhatsAppMessage>(e =>
        {
            e.ToTable("WhatsAppMessages");
            e.Property(x => x.ParentName).IsRequired().HasMaxLength(150);
            e.Property(x => x.Phone).IsRequired().HasMaxLength(20);
            e.Property(x => x.Kind).IsRequired().HasMaxLength(20);
            e.Property(x => x.Template).IsRequired().HasMaxLength(100);
            e.Property(x => x.Language).IsRequired().HasMaxLength(10);
            e.Property(x => x.Variables).IsRequired().HasMaxLength(4000);
            e.Property(x => x.Preview).IsRequired().HasMaxLength(2000);
            e.Property(x => x.FamilyReceiptNo).HasMaxLength(30);
            e.Property(x => x.FeeInvoiceIds).HasMaxLength(500);
            e.Property(x => x.Reference).HasMaxLength(60);
            e.Property(x => x.Status).IsRequired().HasMaxLength(20);
            e.Property(x => x.ProviderMessageId).HasMaxLength(200);
            e.Property(x => x.Error).HasMaxLength(500);
            e.Property(x => x.CreatedByName).IsRequired().HasMaxLength(150);
            e.HasIndex(x => new { x.Status, x.NextTryAt });
            e.HasIndex(x => x.CreatedAt);
            e.HasIndex(x => x.StudentId);
            e.HasIndex(x => x.Reference);   // a receipt's messages
            e.HasIndex(x => x.ProviderMessageId);   // delivery reports
            e.HasOne(x => x.Student).WithMany().HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Cascade);
        });

        // Fees Master (India)
        modelBuilder.Entity<FeeHead>(e =>
        {
            e.ToTable("FeeHeads");
            e.Property(x => x.Name).IsRequired().HasMaxLength(100);
            e.Property(x => x.Frequency).IsRequired().HasMaxLength(20);
            e.Property(x => x.DueDate).HasColumnType("date");
            e.Property(x => x.Amount).HasPrecision(12, 2);
        });
        modelBuilder.Entity<FeeHeadClass>(e =>
        {
            e.ToTable("FeeHeadClasses");
            e.HasKey(x => new { x.FeeHeadId, x.ClassId });
            e.HasIndex(x => x.ClassId);
            e.Property(x => x.Amount).HasPrecision(12, 2);
            e.HasOne(x => x.FeeHead).WithMany(h => h.Classes).HasForeignKey(x => x.FeeHeadId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Class).WithMany().HasForeignKey(x => x.ClassId).OnDelete(DeleteBehavior.Cascade);
        });

        // Fee Structure (India, term-wise fees)
        modelBuilder.Entity<FeeStructure>(e =>
        {
            e.ToTable("FeeStructures");
            e.Property(x => x.Name).IsRequired().HasMaxLength(100);
            e.Property(x => x.Notes).HasMaxLength(2000);
            e.HasIndex(x => new { x.AcademicYearId, x.BranchId });
            e.HasOne(x => x.AcademicYear).WithMany().HasForeignKey(x => x.AcademicYearId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<FeeStructureClass>(e =>
        {
            e.ToTable("FeeStructureClasses");
            e.HasKey(x => new { x.FeeStructureId, x.ClassId });
            e.HasIndex(x => x.ClassId);
            e.Property(x => x.Amount).HasPrecision(12, 2);
            e.HasOne(x => x.FeeStructure).WithMany(s => s.Classes).HasForeignKey(x => x.FeeStructureId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Class).WithMany().HasForeignKey(x => x.ClassId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<FeeStructureItem>(e =>
        {
            e.ToTable("FeeStructureItems");
            e.Property(x => x.Kind).IsRequired().HasMaxLength(20);
            e.Property(x => x.Name).IsRequired().HasMaxLength(100);
            e.Property(x => x.Amount).HasPrecision(12, 2);
            e.HasIndex(x => x.FeeStructureId);
            e.HasOne(x => x.FeeStructure).WithMany(s => s.Items).HasForeignKey(x => x.FeeStructureId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<FeeStructureTerm>(e =>
        {
            e.ToTable("FeeStructureTerms");
            e.Property(x => x.Category).IsRequired().HasMaxLength(20);
            e.Property(x => x.Name).IsRequired().HasMaxLength(60);
            e.Property(x => x.DueDate).HasColumnType("date");
            e.Property(x => x.Percent).HasPrecision(6, 2);
            e.HasIndex(x => x.FeeStructureId);
            e.HasOne(x => x.FeeStructure).WithMany(s => s.Terms).HasForeignKey(x => x.FeeStructureId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<StudentFeePlan>(e =>
        {
            e.ToTable("StudentFeePlans");
            e.Property(x => x.TuitionFee).HasPrecision(12, 2);
            e.Property(x => x.Discount).HasPrecision(12, 2);
            e.Property(x => x.DiscountReason).HasMaxLength(200);
            e.Property(x => x.DiscountByName).HasMaxLength(150);
            e.Property(x => x.TransportName).HasMaxLength(100);
            e.Property(x => x.TransportFee).HasPrecision(12, 2);
            e.Property(x => x.Notes).HasMaxLength(500);
            e.Property(x => x.CreatedByName).IsRequired().HasMaxLength(150);
            e.Ignore(x => x.NetTuition);
            e.HasIndex(x => new { x.StudentId, x.AcademicYearId }).IsUnique();
            e.HasIndex(x => x.AcademicYearId);
            // Plans carry invoices (financial records): a child with a plan can't be deleted (mark inactive instead)
            e.HasOne(x => x.Student).WithMany().HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.AcademicYear).WithMany().HasForeignKey(x => x.AcademicYearId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<FeeStructure>().WithMany().HasForeignKey(x => x.FeeStructureId).OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<FeeItem>(e =>
        {
            e.Property(x => x.Name).IsRequired().HasMaxLength(100);
            e.Property(x => x.Kind).IsRequired().HasMaxLength(20);
            e.Property(x => x.SessionType).HasMaxLength(20);
            e.Property(x => x.Amount).HasPrecision(10, 2);
        });

        modelBuilder.Entity<StudentFeeAddOn>(e =>
        {
            e.HasKey(x => new { x.StudentId, x.FeeItemId });
            e.HasIndex(x => x.FeeItemId);
            e.HasOne(x => x.Student).WithMany().HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.FeeItem).WithMany().HasForeignKey(x => x.FeeItemId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<FeeInvoice>(e =>
        {
            e.Property(x => x.InvoiceNo).IsRequired().HasMaxLength(30);
            e.Property(x => x.IssueDate).HasColumnType("date");
            e.Property(x => x.DueDate).HasColumnType("date");
            e.Property(x => x.Subtotal).HasPrecision(10, 2);
            e.Property(x => x.Discount).HasPrecision(10, 2);
            e.Property(x => x.Total).HasPrecision(10, 2);
            e.Property(x => x.AmountPaid).HasPrecision(10, 2);
            e.Property(x => x.Status).IsRequired().HasMaxLength(20);
            e.Property(x => x.Notes).HasMaxLength(500);
            e.Property(x => x.VoidReason).HasMaxLength(300);
            e.Property(x => x.CreatedByName).IsRequired().HasMaxLength(150);
            e.Property(x => x.Title).HasMaxLength(150);
            e.Property(x => x.Category).HasMaxLength(20);
            e.Ignore(x => x.Balance);
            e.Ignore(x => x.PeriodName);
            e.HasIndex(x => x.StudentFeePlanId);   // no FK: invoices stay even if a plan is removed
            e.HasIndex(x => x.InvoiceNo).IsUnique();
            e.HasIndex(x => new { x.Year, x.Month });
            e.HasIndex(x => new { x.StudentId, x.Year, x.Month });
            // Invoices are financial records: a child with invoices can't be deleted (mark inactive instead)
            e.HasOne(x => x.Student).WithMany().HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<FeeInvoiceLine>(e =>
        {
            e.Property(x => x.Description).IsRequired().HasMaxLength(150);
            e.Property(x => x.Amount).HasPrecision(10, 2);
            e.HasIndex(x => x.InvoiceId);
            e.HasIndex(x => x.FeeHeadId);   // no FK: deleting a fee head keeps invoices as they are
            e.HasOne(x => x.Invoice).WithMany(i => i.Lines).HasForeignKey(x => x.InvoiceId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<FeePayment>(e =>
        {
            e.Property(x => x.ReceiptNo).IsRequired().HasMaxLength(30);
            e.Property(x => x.Amount).HasPrecision(10, 2);
            e.Property(x => x.PaidOn).HasColumnType("date");
            e.Property(x => x.Method).IsRequired().HasMaxLength(30);
            e.Property(x => x.Reference).HasMaxLength(100);
            e.Property(x => x.RecordedByName).IsRequired().HasMaxLength(150);
            e.HasIndex(x => x.ReceiptNo).IsUnique();
            e.HasIndex(x => x.InvoiceId);
            e.HasOne(x => x.Invoice).WithMany(i => i.Payments).HasForeignKey(x => x.InvoiceId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<FeePaymentClaim>(e =>
        {
            e.Property(x => x.Amount).HasPrecision(10, 2);
            e.Property(x => x.PaidOn).HasColumnType("date");
            e.Property(x => x.Method).IsRequired().HasMaxLength(30);
            e.Property(x => x.Reference).HasMaxLength(100);
            e.Property(x => x.Note).HasMaxLength(500);
            e.Property(x => x.SlipName).HasMaxLength(255);
            e.Property(x => x.SlipContentType).HasMaxLength(100);
            e.Property(x => x.Status).IsRequired().HasMaxLength(20);
            e.Property(x => x.RejectReason).HasMaxLength(300);
            e.Property(x => x.CreatedByName).IsRequired().HasMaxLength(150);
            e.Property(x => x.ReviewedByName).HasMaxLength(150);
            e.HasIndex(x => new { x.InvoiceId, x.Status });
            e.HasIndex(x => x.Status);
            e.HasOne(x => x.Invoice).WithMany(i => i.Claims).HasForeignKey(x => x.InvoiceId).OnDelete(DeleteBehavior.Cascade);
        });
    }

    // ── Branches ─────────────────────────────────────────────────────────

    /// <summary>
    /// The branch this request is limited to (set by BranchScopeMiddleware for admins); null = every
    /// branch — also for teachers, parents, employees and background work. The query filters below
    /// read it, so every school query of a branch admin (or of an admin who picked a branch) only
    /// returns that branch's classes, children and everything that hangs off them.
    /// </summary>
    public int? BranchFilter { get; set; }

    /// <summary>
    /// Staff of one branch only — set just for the report pages (Insights, Analytics, the HR part of
    /// the Dashboard; see <c>StaffFollowsBranchAttribute</c>) when the head office picked a branch.
    /// Payroll runs, leave approvals and the statutory returns always see every employee.
    /// </summary>
    public int? StaffBranchFilter { get; set; }

    private void ConfigureBranches(ModelBuilder b)
    {
        b.Entity<Branch>(e =>
        {
            e.ToTable("Branches");
            e.Property(x => x.Name).IsRequired().HasMaxLength(100);
            e.Property(x => x.Code).HasMaxLength(10);
            e.Property(x => x.Address).HasMaxLength(300);
            e.Property(x => x.Phone).HasMaxLength(30);
            e.HasIndex(x => x.Name).IsUnique();
        });

        // A branch with classes, children, staff or logins can't be deleted (Restrict)
        b.Entity<SchoolClass>(e =>
        {
            e.HasOne(x => x.Branch).WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            // Class names are unique within a branch (both branches can have "LKG-A")
            e.HasIndex(x => x.Name).IsUnique(false);
            e.HasIndex(x => new { x.BranchId, x.Name }).IsUnique();
        });
        b.Entity<Student>().HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Employee>().HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<User>().HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<FeeHead>().HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<FeeStructure>().HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Announcement>().HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<SchoolBanner>().HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Story>().HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Parent>().HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Enquiry>().HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<TransportBus>().HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<TransportPerson>().HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<TransportRoute>().HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<MoneyEntry>().HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<DayBookStart>().HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<DayBookLine>().HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<DayBookClose>().HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<LibraryBook>().HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<LibraryCopy>().HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<LibraryStockCheck>().HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<StoreItem>().HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<StoreSize>().HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<StoreSet>().HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<StoreSale>().HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<StorePayment>().HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<StorePurchase>().HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<StoreMove>().HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<GateVisit>().HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<GatePass>().HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<GateBlock>().HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);

        // ── What a branch-limited request sees ──
        // Classes and children of the branch
        b.Entity<SchoolClass>().HasQueryFilter(x => BranchFilter == null || x.BranchId == BranchFilter);
        b.Entity<Student>().HasQueryFilter(x => BranchFilter == null || x.BranchId == BranchFilter);
        // Everything kept per child
        b.Entity<StudentParent>().HasQueryFilter(x => BranchFilter == null || x.Student.BranchId == BranchFilter);
        b.Entity<StudentAttendance>().HasQueryFilter(x => BranchFilter == null || x.Student.BranchId == BranchFilter);
        b.Entity<ParentNote>().HasQueryFilter(x => BranchFilter == null || x.Student.BranchId == BranchFilter);
        b.Entity<PickupPerson>().HasQueryFilter(x => BranchFilter == null || x.Student.BranchId == BranchFilter);
        b.Entity<DailyReport>().HasQueryFilter(x => BranchFilter == null || x.Student.BranchId == BranchFilter);
        b.Entity<Conversation>().HasQueryFilter(x => BranchFilter == null || x.Student.BranchId == BranchFilter);
        b.Entity<ChatMessage>().HasQueryFilter(x => BranchFilter == null || x.Conversation.Student.BranchId == BranchFilter);
        b.Entity<FeeInvoice>().HasQueryFilter(x => BranchFilter == null || x.Student.BranchId == BranchFilter);
        b.Entity<FeeInvoiceLine>().HasQueryFilter(x => BranchFilter == null || x.Invoice.Student.BranchId == BranchFilter);
        b.Entity<FeePayment>().HasQueryFilter(x => BranchFilter == null || x.Invoice.Student.BranchId == BranchFilter);
        b.Entity<FeePaymentClaim>().HasQueryFilter(x => BranchFilter == null || x.Invoice.Student.BranchId == BranchFilter);
        b.Entity<FeeReceipt>().HasQueryFilter(x => BranchFilter == null || x.Student.BranchId == BranchFilter);
        b.Entity<FeeCheque>().HasQueryFilter(x => BranchFilter == null || x.Student.BranchId == BranchFilter);
        b.Entity<OnlinePayment>().HasQueryFilter(x => BranchFilter == null || x.Student.BranchId == BranchFilter);
        b.Entity<WhatsAppMessage>().HasQueryFilter(x => BranchFilter == null || x.Student.BranchId == BranchFilter);
        b.Entity<SmsMessage>().HasQueryFilter(x => BranchFilter == null || x.Student.BranchId == BranchFilter);
        b.Entity<StudentCredit>().HasQueryFilter(x => BranchFilter == null || x.Student.BranchId == BranchFilter);
        b.Entity<StudentDeposit>().HasQueryFilter(x => BranchFilter == null || x.Student.BranchId == BranchFilter);
        b.Entity<StudentFeeAddOn>().HasQueryFilter(x => BranchFilter == null || x.Student.BranchId == BranchFilter);
        b.Entity<StudentAdmission>().HasQueryFilter(x => BranchFilter == null || x.Student.BranchId == BranchFilter);
        b.Entity<StudentDocument>().HasQueryFilter(x => BranchFilter == null || x.Student.BranchId == BranchFilter);
        b.Entity<StudentEnrolment>().HasQueryFilter(x => BranchFilter == null || x.Student.BranchId == BranchFilter);
        b.Entity<TransferCertificate>().HasQueryFilter(x => BranchFilter == null || x.Student.BranchId == BranchFilter);
        b.Entity<IssuedCertificate>().HasQueryFilter(x => BranchFilter == null || x.Student.BranchId == BranchFilter);
        b.Entity<ExamMark>().HasQueryFilter(x => BranchFilter == null || x.Student.BranchId == BranchFilter);
        b.Entity<HallTicketIssue>().HasQueryFilter(x => BranchFilter == null || x.Student.BranchId == BranchFilter);
        b.Entity<ExamRemark>().HasQueryFilter(x => BranchFilter == null || x.Student.BranchId == BranchFilter);
        b.Entity<ExamAttendance>().HasQueryFilter(x => BranchFilter == null || x.Student.BranchId == BranchFilter);
        b.Entity<ExamAreaGrade>().HasQueryFilter(x => BranchFilter == null || x.Student.BranchId == BranchFilter);
        b.Entity<ExamFeeWaiver>().HasQueryFilter(x => BranchFilter == null || x.Student.BranchId == BranchFilter);
        // Admission enquiries (no child yet: the branch the parent asked about)
        b.Entity<Enquiry>().HasQueryFilter(x => BranchFilter == null || x.BranchId == BranchFilter);
        b.Entity<EnquiryFollowUp>().HasQueryFilter(x => BranchFilter == null || x.Enquiry.BranchId == BranchFilter);
        // School transport: every branch has its own buses and routes
        b.Entity<TransportBus>().HasQueryFilter(x => BranchFilter == null || x.BranchId == BranchFilter);
        b.Entity<TransportPerson>().HasQueryFilter(x => BranchFilter == null || x.BranchId == BranchFilter);
        b.Entity<TransportRoute>().HasQueryFilter(x => BranchFilter == null || x.BranchId == BranchFilter);
        b.Entity<TransportStop>().HasQueryFilter(x => BranchFilter == null || x.Route.BranchId == BranchFilter);
        b.Entity<TransportTrip>().HasQueryFilter(x => BranchFilter == null || x.Route.BranchId == BranchFilter);
        b.Entity<StudentTransport>().HasQueryFilter(x => BranchFilter == null || x.Student.BranchId == BranchFilter);
        b.Entity<TransportTripChild>().HasQueryFilter(x => BranchFilter == null || x.Student.BranchId == BranchFilter);
        // Expenses and day book: every branch has its own cash box
        b.Entity<MoneyEntry>().HasQueryFilter(x => BranchFilter == null || x.BranchId == BranchFilter);
        b.Entity<DayBookStart>().HasQueryFilter(x => BranchFilter == null || x.BranchId == BranchFilter);
        b.Entity<DayBookLine>().HasQueryFilter(x => BranchFilter == null || x.BranchId == BranchFilter);
        b.Entity<DayBookClose>().HasQueryFilter(x => BranchFilter == null || x.BranchId == BranchFilter);
        // Library: every branch has its own books
        b.Entity<LibraryBook>().HasQueryFilter(x => BranchFilter == null || x.BranchId == BranchFilter);
        b.Entity<LibraryCopy>().HasQueryFilter(x => BranchFilter == null || x.BranchId == BranchFilter);
        b.Entity<LibraryLoan>().HasQueryFilter(x => BranchFilter == null || x.Copy.BranchId == BranchFilter);
        b.Entity<LibraryReservation>().HasQueryFilter(x => BranchFilter == null || x.Book.BranchId == BranchFilter);
        b.Entity<LibraryStockCheck>().HasQueryFilter(x => BranchFilter == null || x.BranchId == BranchFilter);
        b.Entity<LibraryStockCopy>().HasQueryFilter(x => BranchFilter == null || x.Check.BranchId == BranchFilter);
        // School store: every branch has its own items, stock and sales
        b.Entity<StoreItem>().HasQueryFilter(x => BranchFilter == null || x.BranchId == BranchFilter);
        b.Entity<StoreSize>().HasQueryFilter(x => BranchFilter == null || x.BranchId == BranchFilter);
        b.Entity<StoreSet>().HasQueryFilter(x => BranchFilter == null || x.BranchId == BranchFilter);
        b.Entity<StoreSetLine>().HasQueryFilter(x => BranchFilter == null || x.Set.BranchId == BranchFilter);
        b.Entity<StoreSetClass>().HasQueryFilter(x => BranchFilter == null || x.Set.BranchId == BranchFilter);
        b.Entity<StoreSale>().HasQueryFilter(x => BranchFilter == null || x.BranchId == BranchFilter);
        b.Entity<StoreSaleLine>().HasQueryFilter(x => BranchFilter == null || x.Sale.BranchId == BranchFilter);
        b.Entity<StorePayment>().HasQueryFilter(x => BranchFilter == null || x.BranchId == BranchFilter);
        b.Entity<StorePurchase>().HasQueryFilter(x => BranchFilter == null || x.BranchId == BranchFilter);
        b.Entity<StorePurchaseLine>().HasQueryFilter(x => BranchFilter == null || x.Purchase.BranchId == BranchFilter);
        b.Entity<StoreMove>().HasQueryFilter(x => BranchFilter == null || x.BranchId == BranchFilter);
        // Visitors & Gate: every branch has its own gate; a block without a branch counts everywhere
        b.Entity<GateVisit>().HasQueryFilter(x => BranchFilter == null || x.BranchId == BranchFilter);
        b.Entity<GatePass>().HasQueryFilter(x => BranchFilter == null || x.BranchId == BranchFilter);
        b.Entity<GateBlock>().HasQueryFilter(x => BranchFilter == null || x.BranchId == null || x.BranchId == BranchFilter);
        // Everything kept per class
        b.Entity<ExamPublication>().HasQueryFilter(x => BranchFilter == null || x.Class.BranchId == BranchFilter);
        b.Entity<SchoolClassTeacher>().HasQueryFilter(x => BranchFilter == null || x.Class.BranchId == BranchFilter);
        b.Entity<Homework>().HasQueryFilter(x => BranchFilter == null || x.Class.BranchId == BranchFilter);
        b.Entity<TimetableSlot>().HasQueryFilter(x => BranchFilter == null || x.Class.BranchId == BranchFilter);
        b.Entity<ClassSubject>().HasQueryFilter(x => BranchFilter == null || x.Class.BranchId == BranchFilter);
        b.Entity<ExamClass>().HasQueryFilter(x => BranchFilter == null || x.Class.BranchId == BranchFilter);
        b.Entity<ExamSchedule>().HasQueryFilter(x => BranchFilter == null || x.Class.BranchId == BranchFilter);
        b.Entity<FeeHeadClass>().HasQueryFilter(x => BranchFilter == null || x.Class.BranchId == BranchFilter);
        b.Entity<FeeStructureClass>().HasQueryFilter(x => BranchFilter == null || x.Class.BranchId == BranchFilter);
        b.Entity<StudentFeePlan>().HasQueryFilter(x => BranchFilter == null || x.Student.BranchId == BranchFilter);
        b.Entity<FeeStructure>().HasQueryFilter(x => BranchFilter == null || x.BranchId == null || x.BranchId == BranchFilter);
        // Parents with a child in the branch (Children is already limited to the branch), or added in it
        b.Entity<Parent>().HasQueryFilter(x => BranchFilter == null || x.BranchId == BranchFilter || x.Children.Any());
        // Fees for every branch or this one; notices, banners and stories of this branch
        b.Entity<FeeHead>().HasQueryFilter(x => BranchFilter == null || x.BranchId == null || x.BranchId == BranchFilter);
        b.Entity<Announcement>().HasQueryFilter(x => BranchFilter == null || x.BranchId == BranchFilter);
        b.Entity<SchoolBanner>().HasQueryFilter(x => BranchFilter == null || x.BranchId == BranchFilter);
        b.Entity<Story>().HasQueryFilter(x => BranchFilter == null || x.BranchId == BranchFilter);
        // Report pages only: staff and their HR records of the branch picked
        b.Entity<Employee>().HasQueryFilter(x => StaffBranchFilter == null || x.BranchId == StaffBranchFilter);
        b.Entity<Payroll>().HasQueryFilter(x => StaffBranchFilter == null || x.Employee.BranchId == StaffBranchFilter);
        b.Entity<Attendance>().HasQueryFilter(x => StaffBranchFilter == null || x.Employee.BranchId == StaffBranchFilter);
        b.Entity<AttendancePeriod>().HasQueryFilter(x => StaffBranchFilter == null || x.Employee.BranchId == StaffBranchFilter);
        b.Entity<Timesheet>().HasQueryFilter(x => StaffBranchFilter == null || x.Employee.BranchId == StaffBranchFilter);
        b.Entity<LeaveRequest>().HasQueryFilter(x => StaffBranchFilter == null || x.Employee.BranchId == StaffBranchFilter);
        b.Entity<EmployeeLeaveBalance>().HasQueryFilter(x => StaffBranchFilter == null || x.Employee.BranchId == StaffBranchFilter);

        // Rows that hang off the filtered ones follow them (no orphans in a branch view)
        b.Entity<AnnouncementRead>().HasQueryFilter(x => BranchFilter == null || x.Announcement.BranchId == BranchFilter);
        b.Entity<ConversationRead>().HasQueryFilter(x => BranchFilter == null || x.Conversation.Student.BranchId == BranchFilter);
        b.Entity<ChatAttachment>().HasQueryFilter(x => BranchFilter == null || x.Message.Conversation.Student.BranchId == BranchFilter);
        b.Entity<DailyReportPhoto>().HasQueryFilter(x => BranchFilter == null || x.Report.Student.BranchId == BranchFilter);
        b.Entity<StoryMedia>().HasQueryFilter(x => BranchFilter == null || x.Story.BranchId == BranchFilter);
        b.Entity<HomeworkFile>().HasQueryFilter(x => BranchFilter == null || x.Homework.Class.BranchId == BranchFilter);
        b.Entity<HomeworkDone>().HasQueryFilter(x => BranchFilter == null || x.Homework.Class.BranchId == BranchFilter);
        b.Entity<TimetableLog>().HasQueryFilter(x => BranchFilter == null || x.Slot.Class.BranchId == BranchFilter);
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        StampBranches();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        StampBranches();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    /// <summary>
    /// Keeps branch tags right on every save, in one place:
    ///   • a child's branch follows their class;
    ///   • notices, banners and stories for a class get the class's branch;
    ///   • a branch-limited request (branch admin, or a branch picked in the header) can only add to,
    ///     or move things into, its own branch — whatever the client sent.
    /// </summary>
    private void StampBranches()
    {
        var entries = ChangeTracker.Entries()
            .Where(e => e.State is EntityState.Added or EntityState.Modified)
            .ToList();
        if (entries.Count == 0) return;

        // The class's branch: a class saved in this same call is only in memory yet
        (bool Found, int? BranchId) ClassBranchOf(int classId)
        {
            var local = SchoolClasses.Local.FirstOrDefault(c => c.Id == classId);
            if (local != null) return (true, local.BranchId);
            var row = SchoolClasses.IgnoreQueryFilters().Where(c => c.Id == classId).Select(c => new { c.BranchId }).FirstOrDefault();
            return row == null ? (false, null) : (true, row.BranchId);
        }
        // Unknown class: keep what is there
        int? ClassBranch(int? classId, int? keep) =>
            classId is { } id && ClassBranchOf(id) is { Found: true } c ? c.BranchId : keep;

        foreach (var entry in entries)
        {
            switch (entry.Entity)
            {
                case Student s:
                    if (entry.State == EntityState.Added || entry.Property(nameof(Student.ClassId)).IsModified)
                        s.BranchId = s.ClassId != null ? ClassBranch(s.ClassId, s.BranchId) : s.BranchId ?? BranchFilter;
                    break;
                case Announcement a when a.ClassId != null:
                    a.BranchId = ClassBranch(a.ClassId, a.BranchId);
                    break;
                case SchoolBanner bn when bn.ClassId != null:
                    bn.BranchId = ClassBranch(bn.ClassId, bn.BranchId);
                    break;
                case Story st when st.ClassId != null:
                    st.BranchId = ClassBranch(st.ClassId, st.BranchId);
                    break;
            }

            if (BranchFilter == null) continue;
            // Branch-limited: new things go into this branch; nothing is moved to another one
            var prop = entry.Metadata.FindProperty("BranchId");
            if (prop == null || entry.Entity is User || entry.Entity is Branch) continue;
            var p = entry.Property("BranchId");
            if (entry.State == EntityState.Added && (p.CurrentValue == null || !Equals(p.CurrentValue, BranchFilter)))
                p.CurrentValue = BranchFilter;
            else if (entry.State == EntityState.Modified && p.IsModified && !Equals(p.CurrentValue, BranchFilter))
                p.CurrentValue = p.OriginalValue;
        }
    }
}
