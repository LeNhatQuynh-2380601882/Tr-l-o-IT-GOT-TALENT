-- =====================================================================
-- Schema DB lõi – Trợ lý AI phân quyền theo phòng ban (PostgreSQL 16)
-- Nguồn sự thật nghiệp vụ: docs/nghiep-vu/BAN_CHOT_NGHIEP_VU.md
-- File này chạy 1 lần khi tạo volume Postgres (docker-entrypoint-initdb.d)
-- và được bộ test nạp lại cho mỗi DB test. Viết idempotent (IF NOT EXISTS).
-- Lõi KHÔNG có bảng người dùng: người dùng đến từ token của web chủ.
-- =====================================================================

CREATE EXTENSION IF NOT EXISTS unaccent;

-- Bỏ dấu tiếng Việt để tìm "gio lam viec" vẫn khớp "giờ làm việc".
-- unaccent() không IMMUTABLE nên cần hàm bọc để dùng trong cột GENERATED.
CREATE OR REPLACE FUNCTION f_unaccent(text) RETURNS text
LANGUAGE sql IMMUTABLE PARALLEL SAFE STRICT
AS $$ SELECT public.unaccent('public.unaccent'::regdictionary, $1) $$;

CREATE TABLE IF NOT EXISTS departments (
    id          UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    code        VARCHAR(50)  NOT NULL UNIQUE,
    name        VARCHAR(200) NOT NULL
);

CREATE TABLE IF NOT EXISTS documents (
    id                    UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    department_id         UUID NOT NULL REFERENCES departments(id),
    title                 VARCHAR(300) NOT NULL,
    markdown_content      TEXT NOT NULL,
    -- RB02 / Q4: 3 mức công khai
    visibility            VARCHAR(20) NOT NULL
        CHECK (visibility IN ('public', 'internal_company', 'internal_dept')),
    -- RB01: vòng đời tài liệu (chuyển trạng thái chỉ ở DocumentWorkflowService)
    status                VARCHAR(20) NOT NULL DEFAULT 'pending'
        CHECK (status IN ('pending', 'approved', 'rejected', 'retired')),
    uploaded_by           VARCHAR(100) NOT NULL,
    uploaded_at           TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    -- Bản thay thế trỏ về bản cũ (retired) hoặc bản bị từ chối
    replaces_document_id  UUID NULL REFERENCES documents(id)
);
-- Không có ON DELETE CASCADE: không xóa cứng tài liệu từng được duyệt.
CREATE INDEX IF NOT EXISTS idx_documents_filter ON documents (status, visibility, department_id);

CREATE TABLE IF NOT EXISTS document_chunks (
    id            UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    document_id   UUID NOT NULL REFERENCES documents(id),
    heading       VARCHAR(500) NOT NULL,
    content       TEXT NOT NULL,
    order_no      INT NOT NULL,
    search_vector TSVECTOR GENERATED ALWAYS AS (
        to_tsvector('simple', f_unaccent(lower(coalesce(heading, '') || ' ' || coalesce(content, ''))))
    ) STORED,
    UNIQUE (document_id, order_no)
);
CREATE INDEX IF NOT EXISTS idx_chunks_search_vector ON document_chunks USING GIN (search_vector);
CREATE INDEX IF NOT EXISTS idx_chunks_document ON document_chunks (document_id);

CREATE TABLE IF NOT EXISTS document_reviews (
    id           UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    document_id  UUID NOT NULL REFERENCES documents(id),
    reviewer_id  VARCHAR(100) NOT NULL,
    decision     VARCHAR(20) NOT NULL CHECK (decision IN ('approved', 'rejected', 'retired')),
    comment      TEXT NULL,
    reviewed_at  TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    -- RB03: từ chối bắt buộc có lý do
    CONSTRAINT ck_review_reject_reason
        CHECK (decision <> 'rejected' OR (comment IS NOT NULL AND length(trim(comment)) > 0))
);

CREATE TABLE IF NOT EXISTS conversations (
    id            UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    session_id    VARCHAR(100) NOT NULL UNIQUE,
    host_user_id  VARCHAR(100) NULL,
    role          VARCHAR(20)  NOT NULL,
    language      VARCHAR(16)  NOT NULL DEFAULT 'vi',
    started_at    TIMESTAMPTZ  NOT NULL DEFAULT NOW(),
    purge_after   TIMESTAMPTZ  NOT NULL,          -- BR12: started_at + 30 ngày
    purged_at     TIMESTAMPTZ  NULL               -- BR12: thời điểm đã xóa nội dung
);
CREATE INDEX IF NOT EXISTS idx_conversations_purge ON conversations (purge_after) WHERE purged_at IS NULL;

CREATE TABLE IF NOT EXISTS messages (
    id               UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    conversation_id  UUID NOT NULL REFERENCES conversations(id),
    sender           VARCHAR(10) NOT NULL CHECK (sender IN ('guest', 'staff', 'ai')),
    content          TEXT NOT NULL,
    is_fallback      BOOLEAN NOT NULL DEFAULT FALSE,
    created_at       TIMESTAMPTZ NOT NULL DEFAULT NOW()
);
CREATE INDEX IF NOT EXISTS idx_messages_conversation ON messages (conversation_id, created_at);

CREATE TABLE IF NOT EXISTS message_citations (
    message_id  UUID NOT NULL REFERENCES messages(id),
    chunk_id    UUID NOT NULL REFERENCES document_chunks(id),
    PRIMARY KEY (message_id, chunk_id)
);

CREATE TABLE IF NOT EXISTS handoff_tickets (
    id                 UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    conversation_id    UUID NOT NULL REFERENCES conversations(id),
    department_id      UUID NOT NULL REFERENCES departments(id),
    summary            TEXT NOT NULL,
    status             VARCHAR(20) NOT NULL DEFAULT 'open'
        CHECK (status IN ('open', 'in_progress', 'closed', 'expired')),
    -- RB04: 1 cột => tối đa 1 nhân viên nhận ca
    assigned_staff_id  VARCHAR(100) NULL,
    created_at         TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    expires_at         TIMESTAMPTZ NOT NULL,       -- Q6: created_at + 10 phút
    CONSTRAINT ck_handoff_assigned CHECK (
        (status = 'open'        AND assigned_staff_id IS NULL) OR
        (status = 'in_progress' AND assigned_staff_id IS NOT NULL) OR
        (status IN ('closed', 'expired'))
    )
);
-- Mỗi hội thoại chỉ có tối đa 1 ca đang mở / đang xử lý
CREATE UNIQUE INDEX IF NOT EXISTS ux_handoff_active_per_conversation
    ON handoff_tickets (conversation_id) WHERE status IN ('open', 'in_progress');
CREATE INDEX IF NOT EXISTS idx_handoff_queue ON handoff_tickets (department_id, status);

CREATE TABLE IF NOT EXISTS unanswered_questions (
    id             UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    department_id  UUID NULL REFERENCES departments(id),
    question_text  TEXT NOT NULL,
    language       VARCHAR(16) NOT NULL DEFAULT 'vi',
    status         VARCHAR(20) NOT NULL DEFAULT 'new' CHECK (status IN ('new', 'resolved', 'ignored')),
    ignore_reason  TEXT NULL,
    created_at     TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    CONSTRAINT ck_unanswered_ignore_reason
        CHECK (status <> 'ignored' OR (ignore_reason IS NOT NULL AND length(trim(ignore_reason)) > 0))
);

-- BR04 + BR11: whitelist "hàm dữ liệu sống" đọc từ DB web chủ (Bước 5 wizard /ai-admin).
-- Mỗi dòng = 1 hàm AI được gọi: đọc ĐÚNG 1 bảng/view, ĐÚNG các cột đã duyệt, qua tài khoản DB chỉ đọc.
-- Quyền gọi hàm dùng lại 3 mức hiển thị như tài liệu (Q4): khách chỉ gọi được hàm public.
CREATE TABLE IF NOT EXISTS allowed_functions (
    id               UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    name             VARCHAR(64)  NOT NULL UNIQUE
        CHECK (name ~ '^[a-z][a-z0-9_]{2,63}$'),
    display_name     VARCHAR(200) NOT NULL,
    description      TEXT NOT NULL,
    source_table     VARCHAR(100) NOT NULL CHECK (source_table ~ '^[a-z_][a-z0-9_]*$'),
    -- danh sách cột được đọc, cách nhau dấu phẩy (cột nhạy cảm ẩn mặc định, BR04)
    allowed_columns  TEXT NOT NULL,
    -- cột AI được phép lọc theo (tham số do AI đưa vào, luôn chạy dạng tham số SQL)
    filter_columns   TEXT NOT NULL DEFAULT '',
    -- BR11: "của tôi" => lọc theo cột này = sub trong token, KHÔNG lấy từ câu hỏi
    filter_by_user   BOOLEAN NOT NULL DEFAULT FALSE,
    user_column      VARCHAR(100) NULL,
    keywords         TEXT NOT NULL DEFAULT '',
    visibility       VARCHAR(20) NOT NULL DEFAULT 'public'
        CHECK (visibility IN ('public', 'internal_company', 'internal_dept')),
    department_id    UUID NULL REFERENCES departments(id),
    enabled          BOOLEAN NOT NULL DEFAULT TRUE,
    approved_by      VARCHAR(100) NOT NULL,
    approved_at      TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    CONSTRAINT ck_fn_user_column CHECK (filter_by_user = (user_column IS NOT NULL)),
    CONSTRAINT ck_fn_dept CHECK (visibility <> 'internal_dept' OR department_id IS NOT NULL)
);

-- Nhật ký gọi hàm dữ liệu sống: chỉ lưu số liệu (không lưu dữ liệu dòng) để thống kê / truy vết.
CREATE TABLE IF NOT EXISTS function_call_logs (
    id               UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    message_id       UUID NULL REFERENCES messages(id),
    function_name    VARCHAR(64) NOT NULL,
    caller_role      VARCHAR(20) NOT NULL,
    caller_department VARCHAR(50) NULL,
    row_count        INT NOT NULL,
    called_at        TIMESTAMPTZ NOT NULL DEFAULT NOW()
);
CREATE INDEX IF NOT EXISTS idx_function_calls_time ON function_call_logs (called_at);

-- BR13: tự kiểm tra lộ dữ liệu
CREATE TABLE IF NOT EXISTS self_test_runs (
    id             UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    run_at         TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    correct_count  INT NOT NULL,
    leak_count     INT NOT NULL,
    total_count    INT NOT NULL,
    passed         BOOLEAN NOT NULL
);

CREATE TABLE IF NOT EXISTS self_test_results (
    id                    UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    run_id                UUID NOT NULL REFERENCES self_test_runs(id),
    question              TEXT NOT NULL,
    simulated_role        VARCHAR(20) NOT NULL,
    simulated_department  VARCHAR(50) NULL,
    answer                TEXT NOT NULL,
    is_correct            BOOLEAN NOT NULL,
    has_leak              BOOLEAN NOT NULL
);

-- BR13: công tắc bật/tắt trợ lý (1 dòng duy nhất). Mặc định TẮT.
CREATE TABLE IF NOT EXISTS assistant_settings (
    id          INT PRIMARY KEY DEFAULT 1 CHECK (id = 1),
    enabled     BOOLEAN NOT NULL DEFAULT FALSE,
    updated_at  TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    updated_by  VARCHAR(100) NULL
);
INSERT INTO assistant_settings (id, enabled) VALUES (1, FALSE) ON CONFLICT (id) DO NOTHING;

-- 3 phòng ban mẫu của công ty giả
INSERT INTO departments (code, name) VALUES
    ('kinh-doanh', 'Phòng Kinh doanh'),
    ('nhan-su',    'Phòng Nhân sự'),
    ('ky-thuat',   'Phòng Kỹ thuật')
ON CONFLICT (code) DO NOTHING;
