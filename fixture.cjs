const { openSync, closeSync } = require('node:fs');
const { DatabaseSync } = require('node:sqlite');
const file = process.argv[2];
if (!file) throw new Error('Provide an unused path for the SQLite fixture.');
closeSync(openSync(file, 'wx'));

const db = new DatabaseSync(file);
try {
  db.exec('CREATE TABLE logs (ts INTEGER, level TEXT, target TEXT, feedback_log_body TEXT)');
  const add = db.prepare('INSERT INTO logs VALUES (?, ?, ?, ?)');
  const model = 'codex_models_manager::manager';
  const now = Math.floor(Date.now() / 1000);
  for (const [secondsAgo, target, message] of [
    [300, model, '403 Forbidden Unable to load site'],
    [2100, model, '403 Forbidden'],
    [16, 'codex_api::endpoint::responses_websocket', 'failed to connect to Responses WebSocket'],
    [8, model, 'failed to refresh available models: request timed out'],
    [9, 'codex_mcp_startup', 'MCP server startup failed gpt-niang-usage'],
    [1, 'unrelated', '403 Forbidden'],
    [2, 'codex_core::config', 'unrelated configuration entry'],
  ]) {
    add.run(now - secondsAgo, 'ERROR', target, message);
  }
} finally {
  db.close();
}
