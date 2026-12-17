-- Khoi tao schema DB loi cho Tro ly AI phan quyen (PostgreSQL 16)

CREATE EXTENSION IF NOT EXISTS "pgcrypto";

CREATE TABLE IF NOT EXISTS departments (
    id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    code VARCHAR(50) UNIQUE NOT NULL,
    name VARCHAR(200) NOT NULL,
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

CREATE TABLE IF NOT EXISTS documents (
    id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    department_id UUID NOT NULL REFERENCES departments(id) ON DELETE CASCADE,
    title VARCHAR(300) NOT NULL,
    markdown_content TEXT NOT NULL,
    visibility SMALLINT NOT NULL DEFAULT 0, -- 0: Public, 1: Internal (BR02)
    status SMALLINT NOT NULL DEFAULT 0,     -- 0: Pending, 1: Approved, 2: Rejected (BR06)
    search_vector TSVECTOR GENERATED ALWAYS AS (
        to_tsvector('simple', coalesce(title, '') || ' ' || coalesce(markdown_content, ''))
    ) STORED,
    created_by VARCHAR(100),
    approved_by VARCHAR(100),
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    approved_at TIMESTAMPTZ
);

CREATE INDEX IF NOT EXISTS idx_documents_search_vector ON documents USING GIN (search_vector);
CREATE INDEX IF NOT EXISTS idx_documents_dept_vis_status ON documents (department_id, visibility, status);

CREATE TABLE IF NOT EXISTS unanswered_questions (
    id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    question_text TEXT NOT NULL,
    predicted_department_code VARCHAR(50),
    language VARCHAR(16) NOT NULL DEFAULT 'vi',
    resolved BOOLEAN NOT NULL DEFAULT FALSE,
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

CREATE TABLE IF NOT EXISTS handoff_tickets (
    id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    session_id VARCHAR(100) NOT NULL,
    department_code VARCHAR(50) NOT NULL,
    conversation_summary TEXT NOT NULL,
    status VARCHAR(20) NOT NULL DEFAULT 'open',
    assigned_staff_id VARCHAR(100),
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    updated_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

-- Du lieu mau 3 phong ban mac dinh cho cong ty gia
INSERT INTO departments (code, name) VALUES
    ('kinh-doanh', 'Phòng Kinh doanh'),
    ('nhan-su', 'Phòng Nhân sự'),
    ('ky-thuat', 'Phòng Kỹ thuật')
ON CONFLICT (code) DO NOTHING;
