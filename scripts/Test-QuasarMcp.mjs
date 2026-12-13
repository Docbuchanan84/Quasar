import assert from 'node:assert/strict';
import { spawn } from 'node:child_process';
import { once } from 'node:events';
import { createInterface } from 'node:readline';
import { fileURLToPath } from 'node:url';

const [dotnet = 'dotnet', assembly = fileURLToPath(new URL(
  '../src/Quasar.Mcp/bin/Release/net10.0/Quasar.Mcp.dll', import.meta.url)), ...serverArgs] = process.argv.slice(2);
const live = serverArgs[0] === '--live-url';
const child = spawn(dotnet, [assembly, ...serverArgs], { stdio: ['pipe', 'pipe', 'inherit'], windowsHide: true });
const lines = createInterface({ input: child.stdout })[Symbol.asyncIterator]();
const closed = once(child, 'close');
closed.catch(() => {});
const watchdog = setTimeout(() => child.kill(), 90_000);
let requestId = 0;

async function request(method, params = {}) {
  const id = ++requestId;
  child.stdin.write(JSON.stringify({ jsonrpc: '2.0', id, method, params }) + '\n');
  const line = await lines.next();
  assert(!line.done, 'MCP server closed before replying to ' + method);
  const message = JSON.parse(line.value);
  assert.equal(message.id, id);
  assert.equal(message.error, undefined, JSON.stringify(message.error));
  return message.result;
}

async function call(name, args = {}, expectError = false) {
  const result = await request('tools/call', { name, arguments: args });
  assert.equal(Boolean(result.isError), expectError, JSON.stringify(result.content).slice(0, 600));
  return JSON.parse(result.content[0].text);
}

try {
  const init = await request('initialize', {
    protocolVersion: '2025-11-25', capabilities: {}, clientInfo: { name: 'quasar-smoke', version: '1.0.0' },
  });
  assert.equal(init.serverInfo.name, live ? 'quasar-live' : 'quasar');
  child.stdin.write('{"jsonrpc":"2.0","method":"notifications/initialized"}\n');
  const { tools } = await request('tools/list');
  assert(tools.some(tool => tool.name === 'quasar_read'));
  assert(tools.some(tool => tool.name === 'quasar_write'));

  const health = await call('quasar_read', { path: '/api/health' });
  assert.equal(health.data.application, 'Quasar');
  const status = await call('quasar_status');
  assert.equal(status.target, live ? 'live' : 'disposable');
  const { routes } = await call('quasar_routes');
  assert(routes.includes('GET /api/lab'));
  assert(routes.includes('POST /api/universe/clock/advance'));
  assert(!routes.some(route => route.includes('/publish/') || route.includes('notification')));

  await call('quasar_read', { path: '/api/lab/../health' }, true);
  await call('quasar_read', { path: '/api/lab/%2e%2e/health' }, true);
  await call('quasar_read', { path: 'https://example.invalid/api/health' }, true);
  await call('quasar_read', { path: '/api/graph-studio/projects/example/publish/jobs' }, true);

  if (live) {
    assert(!routes.some(route => route.includes('/api/graph-studio')));
    await call('quasar_start', {}, true);
    assert.equal(typeof status.savedCampaigns, 'number');
    console.log('PASS: Live MCP handshake, Tailscale health, campaign inventory and routing boundaries.');
  } else {
    assert(routes.includes('GET /api/graph-studio/projects'));
    assert.equal(status.legacy.hasCampaign, false);
    assert.equal(status.seeded.hasCampaign, false);

    await call('quasar_start', { displayName: 'MCP test Sol' });
    const started = await call('quasar_status');
    assert.equal(started.legacy.campaign.displayName, 'MCP test Sol');
    const { instanceId, revision } = started.legacy;
    const read = (path, select, query) => call('quasar_read', { path, select, query });
    const before = await read('/api/lab', ['/world/elapsedTicks', '/world/ship']);
    const course = await read('/api/lab/course-preview',
      ['/fastest/previewId', '/fastest/revision', '/fastest/trajectory/travelSeconds'],
      { mode: 'auto', shipId: 'ship-pathfinder', destinationId: 'planet-earth', arrivalKind: 'approach' });
    assert(course.data['/fastest/previewId']);
    assert.equal(course.data['/fastest/revision'], revision);
    assert.equal((await call('quasar_status')).legacy.revision, revision);
    const body = { instanceId, revision, operation: 'commit-course', previewId: course.data['/fastest/previewId'] };
    const commit = await call('quasar_write', {
      path: '/api/lab/commands', body, select: ['/revision', '/world/trajectory/arrivalTicks'],
    });
    assert(commit.data['/world/trajectory/arrivalTicks']);
    const stale = await call('quasar_write', { path: '/api/lab/commands', body }, true);
    assert.equal(stale.status, 409);
    const advanced = await call('quasar_advance', {
      family: 'legacy', instanceId, revision: commit.data['/revision'], seconds: 1,
    });
    assert.equal(advanced.data['/running'], false);
    assert.equal(BigInt(advanced.data['/world/elapsedTicks']) - BigInt(before.data['/world/elapsedTicks']), 10_000_000n);

    const legacyId = started.legacy.campaign.id;
    assert.equal((await call('quasar_resume', { campaignId: legacyId })).mode, 'attach-active');
    await call('quasar_start', { displayName: 'MCP alternate Sol' });
    const reloaded = await call('quasar_resume', { campaignId: legacyId });
    assert.equal(reloaded.mode, 'load-checkpoint');
    assert.equal(reloaded.session.campaign.id, legacyId);

    const seedHex = '0000000000000000000000000000002a';
    const seeded = (await call('quasar_start', { family: 'seeded', seedHex })).data;
    assert.equal(seeded.seedHex, seedHex);
    assert(seeded.activeSystemIds.length > 0);
    const seededAdvance = await call('quasar_advance', {
      family: 'seeded', instanceId: seeded.instanceId, revision: seeded.revision, seconds: 60,
    });
    assert.equal(BigInt(seededAdvance.data.status.atTicks) - BigInt(seeded.atTicks), 600_000_000n);
    await call('quasar_start', { family: 'seeded', displayName: 'MCP alternate universe' });
    const restoredUniverse = await call('quasar_resume', { campaignId: seeded.campaign.id });
    assert.equal(restoredUniverse.mode, 'load-checkpoint');
    assert.equal(restoredUniverse.session.seedHex, seedHex);
    console.log('PASS: MCP handshake, isolated Sol and seeded campaigns, preview and commit, stale revision, resume, and both clocks.');
  }
} finally {
  child.stdin.end();
  try {
    const [exitCode] = await closed;
    assert.equal(exitCode, 0);
  } finally { clearTimeout(watchdog); }
}
