using CoreApi.Models;
using Microsoft.EntityFrameworkCore;

namespace CoreApi.Data;

/// <summary>
/// DbContext của lõi. Schema do Data/init.sql tạo (không dùng EF migration),
/// ở đây chỉ ánh xạ tên bảng/cột snake_case.
/// </summary>
public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    public DbSet<Department> Departments => Set<Department>();
    public DbSet<Document> Documents => Set<Document>();
    public DbSet<DocumentChunk> DocumentChunks => Set<DocumentChunk>();
    public DbSet<DocumentReview> DocumentReviews => Set<DocumentReview>();
    public DbSet<Conversation> Conversations => Set<Conversation>();
    public DbSet<Message> Messages => Set<Message>();
    public DbSet<MessageCitation> MessageCitations => Set<MessageCitation>();
    public DbSet<HandoffTicket> HandoffTickets => Set<HandoffTicket>();
    public DbSet<UnansweredQuestion> UnansweredQuestions => Set<UnansweredQuestion>();
    public DbSet<SelfTestRun> SelfTestRuns => Set<SelfTestRun>();
    public DbSet<SelfTestResult> SelfTestResults => Set<SelfTestResult>();
    public DbSet<AssistantSettings> AssistantSettings => Set<AssistantSettings>();
    public DbSet<AllowedFunction> AllowedFunctions => Set<AllowedFunction>();
    public DbSet<FunctionCallLog> FunctionCallLogs => Set<FunctionCallLog>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<Department>(e =>
        {
            e.ToTable("departments");
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.Code).HasColumnName("code");
            e.Property(x => x.Name).HasColumnName("name");
        });

        b.Entity<Document>(e =>
        {
            e.ToTable("documents");
            e.HasOne<Document>().WithMany().HasForeignKey(x => x.ReplacesDocumentId);
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.DepartmentId).HasColumnName("department_id");
            e.Property(x => x.Title).HasColumnName("title");
            e.Property(x => x.MarkdownContent).HasColumnName("markdown_content");
            e.Property(x => x.Visibility).HasColumnName("visibility");
            e.Property(x => x.Status).HasColumnName("status");
            e.Property(x => x.UploadedBy).HasColumnName("uploaded_by");
            e.Property(x => x.UploadedAt).HasColumnName("uploaded_at");
            e.Property(x => x.ReplacesDocumentId).HasColumnName("replaces_document_id");
            e.HasOne(x => x.Department).WithMany().HasForeignKey(x => x.DepartmentId);
            e.HasMany(x => x.Chunks).WithOne(x => x.Document!).HasForeignKey(x => x.DocumentId);
        });

        b.Entity<DocumentChunk>(e =>
        {
            e.ToTable("document_chunks");
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.DocumentId).HasColumnName("document_id");
            e.Property(x => x.Heading).HasColumnName("heading");
            e.Property(x => x.Content).HasColumnName("content");
            e.Property(x => x.OrderNo).HasColumnName("order_no");
        });

        b.Entity<DocumentReview>(e =>
        {
            e.ToTable("document_reviews");
            e.HasOne<Document>().WithMany().HasForeignKey(x => x.DocumentId);
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.DocumentId).HasColumnName("document_id");
            e.Property(x => x.ReviewerId).HasColumnName("reviewer_id");
            e.Property(x => x.Decision).HasColumnName("decision");
            e.Property(x => x.Comment).HasColumnName("comment");
            e.Property(x => x.ReviewedAt).HasColumnName("reviewed_at");
        });

        b.Entity<Conversation>(e =>
        {
            e.ToTable("conversations");
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.SessionId).HasColumnName("session_id");
            e.Property(x => x.HostUserId).HasColumnName("host_user_id");
            e.Property(x => x.Role).HasColumnName("role");
            e.Property(x => x.Language).HasColumnName("language");
            e.Property(x => x.StartedAt).HasColumnName("started_at");
            e.Property(x => x.PurgeAfter).HasColumnName("purge_after");
            e.Property(x => x.PurgedAt).HasColumnName("purged_at");
        });

        b.Entity<Message>(e =>
        {
            e.ToTable("messages");
            e.HasOne<Conversation>().WithMany().HasForeignKey(x => x.ConversationId);
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.ConversationId).HasColumnName("conversation_id");
            e.Property(x => x.Sender).HasColumnName("sender");
            e.Property(x => x.Content).HasColumnName("content");
            e.Property(x => x.IsFallback).HasColumnName("is_fallback");
            e.Property(x => x.CreatedAt).HasColumnName("created_at");
        });

        b.Entity<MessageCitation>(e =>
        {
            e.ToTable("message_citations");
            e.HasOne<Message>().WithMany().HasForeignKey(x => x.MessageId);
            e.HasOne<DocumentChunk>().WithMany().HasForeignKey(x => x.ChunkId);
            e.HasKey(x => new { x.MessageId, x.ChunkId });
            e.Property(x => x.MessageId).HasColumnName("message_id");
            e.Property(x => x.ChunkId).HasColumnName("chunk_id");
        });

        b.Entity<HandoffTicket>(e =>
        {
            e.ToTable("handoff_tickets");
            e.HasOne<Conversation>().WithMany().HasForeignKey(x => x.ConversationId);
            e.HasOne<Department>().WithMany().HasForeignKey(x => x.DepartmentId);
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.ConversationId).HasColumnName("conversation_id");
            e.Property(x => x.DepartmentId).HasColumnName("department_id");
            e.Property(x => x.Summary).HasColumnName("summary");
            e.Property(x => x.Status).HasColumnName("status");
            e.Property(x => x.AssignedStaffId).HasColumnName("assigned_staff_id");
            e.Property(x => x.CreatedAt).HasColumnName("created_at");
            e.Property(x => x.ExpiresAt).HasColumnName("expires_at");
        });

        b.Entity<UnansweredQuestion>(e =>
        {
            e.ToTable("unanswered_questions");
            e.HasOne<Department>().WithMany().HasForeignKey(x => x.DepartmentId);
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.DepartmentId).HasColumnName("department_id");
            e.Property(x => x.QuestionText).HasColumnName("question_text");
            e.Property(x => x.Language).HasColumnName("language");
            e.Property(x => x.Status).HasColumnName("status");
            e.Property(x => x.IgnoreReason).HasColumnName("ignore_reason");
            e.Property(x => x.CreatedAt).HasColumnName("created_at");
        });

        b.Entity<SelfTestRun>(e =>
        {
            e.ToTable("self_test_runs");
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.RunAt).HasColumnName("run_at");
            e.Property(x => x.CorrectCount).HasColumnName("correct_count");
            e.Property(x => x.LeakCount).HasColumnName("leak_count");
            e.Property(x => x.TotalCount).HasColumnName("total_count");
            e.Property(x => x.Passed).HasColumnName("passed");
            e.HasMany(x => x.Results).WithOne().HasForeignKey(x => x.RunId);
        });

        b.Entity<SelfTestResult>(e =>
        {
            e.ToTable("self_test_results");
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.RunId).HasColumnName("run_id");
            e.Property(x => x.Question).HasColumnName("question");
            e.Property(x => x.SimulatedRole).HasColumnName("simulated_role");
            e.Property(x => x.SimulatedDepartment).HasColumnName("simulated_department");
            e.Property(x => x.Answer).HasColumnName("answer");
            e.Property(x => x.IsCorrect).HasColumnName("is_correct");
            e.Property(x => x.HasLeak).HasColumnName("has_leak");
        });

        b.Entity<AllowedFunction>(e =>
        {
            e.ToTable("allowed_functions");
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.Name).HasColumnName("name");
            e.Property(x => x.DisplayName).HasColumnName("display_name");
            e.Property(x => x.Description).HasColumnName("description");
            e.Property(x => x.SourceTable).HasColumnName("source_table");
            e.Property(x => x.AllowedColumns).HasColumnName("allowed_columns");
            e.Property(x => x.FilterColumns).HasColumnName("filter_columns");
            e.Property(x => x.FilterByUser).HasColumnName("filter_by_user");
            e.Property(x => x.UserColumn).HasColumnName("user_column");
            e.Property(x => x.Keywords).HasColumnName("keywords");
            e.Property(x => x.Visibility).HasColumnName("visibility");
            e.Property(x => x.DepartmentId).HasColumnName("department_id");
            e.Property(x => x.Enabled).HasColumnName("enabled");
            e.Property(x => x.ApprovedBy).HasColumnName("approved_by");
            e.Property(x => x.ApprovedAt).HasColumnName("approved_at");
            e.HasOne(x => x.Department).WithMany().HasForeignKey(x => x.DepartmentId);
        });

        b.Entity<FunctionCallLog>(e =>
        {
            e.ToTable("function_call_logs");
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.MessageId).HasColumnName("message_id");
            e.Property(x => x.FunctionName).HasColumnName("function_name");
            e.Property(x => x.CallerRole).HasColumnName("caller_role");
            e.Property(x => x.CallerDepartment).HasColumnName("caller_department");
            e.Property(x => x.RowCount).HasColumnName("row_count");
            e.Property(x => x.CalledAt).HasColumnName("called_at");
            // Khai báo quan hệ để EF chèn messages trước function_call_logs (FK)
            e.HasOne<Message>().WithMany().HasForeignKey(x => x.MessageId);
        });

        b.Entity<AssistantSettings>(e =>
        {
            e.ToTable("assistant_settings");
            e.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
            e.Property(x => x.Enabled).HasColumnName("enabled");
            e.Property(x => x.UpdatedAt).HasColumnName("updated_at");
            e.Property(x => x.UpdatedBy).HasColumnName("updated_by");
        });
    }
}
