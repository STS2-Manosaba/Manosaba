// Call one Rigby2D MCP tool over stdio (same server Claude Code uses via .mcp.json).
// usage: node rig.mjs <tool> '<json args>'      run a tool
//        node rig.mjs --schema <tool>           print a tool's schema
// Env: RIGBY2D_DIR (Rigby2D checkout, default F:/tools/rigby2d)
//      RIGBY_WORK  (workspace root; relative paths resolve here, default ./sherry next to this script)
import { spawn } from 'node:child_process';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';

const here = dirname(fileURLToPath(import.meta.url));
const rigby = process.env.RIGBY2D_DIR || 'F:/tools/rigby2d';
const work = process.env.RIGBY_WORK || join(here, 'sherry');
const [, , tool, argStr = '{}'] = process.argv;

const p = spawn('node', [join(rigby, 'src/mcp/server.js'), '--root', work]);
let buf = '';
const send = (o) => p.stdin.write(JSON.stringify(o) + '\n');
p.stdout.on('data', (d) => {
  buf += d;
  let i;
  while ((i = buf.indexOf('\n')) >= 0) {
    const line = buf.slice(0, i);
    buf = buf.slice(i + 1);
    let msg;
    try { msg = JSON.parse(line); } catch { continue; }
    if (msg.id !== 2) continue;
    if (tool === '--schema') {
      for (const t of msg.result.tools) if (t.name === argStr) console.log(JSON.stringify(t, null, 1));
    } else {
      console.log(JSON.stringify(msg.result ?? msg.error, null, 1));
      if (msg.result?.isError) process.exitCode = 1;
    }
    p.kill();
  }
});
p.stderr.on('data', (d) => process.stderr.write(d));
send({ jsonrpc: '2.0', id: 1, method: 'initialize', params: { protocolVersion: '2025-06-18', capabilities: {}, clientInfo: { name: 'rig.mjs', version: '1' } } });
send({ jsonrpc: '2.0', method: 'notifications/initialized' });
if (tool === '--schema') send({ jsonrpc: '2.0', id: 2, method: 'tools/list' });
else send({ jsonrpc: '2.0', id: 2, method: 'tools/call', params: { name: tool, arguments: JSON.parse(argStr) } });
