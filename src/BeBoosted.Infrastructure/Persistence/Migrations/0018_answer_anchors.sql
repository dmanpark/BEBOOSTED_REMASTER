-- 0018: an answer may be anchored to a passage of a note (a margin annotation). Additive only:
-- existing answers keep all three columns null, which is what a chat answer is. Deleting the
-- anchor note cascades the answer, and the trigger then removes the answer's provenance (and,
-- through its FK, the sources), which the provenance -> answer cascade alone would leave behind.
ALTER TABLE ai_answers ADD COLUMN anchor_resource_id TEXT REFERENCES resources (id) ON DELETE CASCADE;
ALTER TABLE ai_answers ADD COLUMN anchor_text TEXT;
ALTER TABLE ai_answers ADD COLUMN anchor_offset INTEGER;
CREATE INDEX idx_ai_answers_anchor ON ai_answers (anchor_resource_id);

CREATE TRIGGER trg_ai_answers_drop_provenance AFTER DELETE ON ai_answers
WHEN old.anchor_resource_id IS NOT NULL
BEGIN
  DELETE FROM ai_provenance WHERE id = old.provenance_id;
END;
