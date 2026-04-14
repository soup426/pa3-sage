-- PA3 schema (MySQL)

CREATE DATABASE IF NOT EXISTS pa3;
USE pa3;

-- Track ingested RAG source documents (notes/web/etc.)
CREATE TABLE IF NOT EXISTS rag_documents (
  id BIGINT PRIMARY KEY AUTO_INCREMENT,
  source_type VARCHAR(32) NOT NULL,       -- notes | web | db
  title VARCHAR(512) NULL,
  uri VARCHAR(2048) NULL,
  path VARCHAR(2048) NULL,
  content_hash CHAR(64) NOT NULL,
  created_at TIMESTAMP NOT NULL DEFAULT CURRENT_TIMESTAMP,
  UNIQUE KEY uq_rag_doc_hash (source_type, content_hash),
  KEY idx_rag_doc_source (source_type)
);

-- Store chunks + embeddings. Embeddings stored as JSON array of floats.
CREATE TABLE IF NOT EXISTS rag_chunks (
  id BIGINT PRIMARY KEY AUTO_INCREMENT,
  document_id BIGINT NOT NULL,
  chunk_index INT NOT NULL,
  content MEDIUMTEXT NOT NULL,
  embedding_json JSON NOT NULL,
  created_at TIMESTAMP NOT NULL DEFAULT CURRENT_TIMESTAMP,
  KEY idx_rag_chunks_doc (document_id),
  CONSTRAINT fk_rag_chunks_doc FOREIGN KEY (document_id) REFERENCES rag_documents(id) ON DELETE CASCADE
);

-- Optional chat persistence (can be used later)
CREATE TABLE IF NOT EXISTS chat_sessions (
  id BIGINT PRIMARY KEY AUTO_INCREMENT,
  created_at TIMESTAMP NOT NULL DEFAULT CURRENT_TIMESTAMP
);

CREATE TABLE IF NOT EXISTS chat_messages (
  id BIGINT PRIMARY KEY AUTO_INCREMENT,
  session_id BIGINT NOT NULL,
  role VARCHAR(16) NOT NULL, -- user | assistant | system
  content MEDIUMTEXT NOT NULL,
  created_at TIMESTAMP NOT NULL DEFAULT CURRENT_TIMESTAMP,
  KEY idx_chat_messages_session (session_id),
  CONSTRAINT fk_chat_messages_session FOREIGN KEY (session_id) REFERENCES chat_sessions(id) ON DELETE CASCADE
);

