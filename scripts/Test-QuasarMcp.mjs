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
    protocolVersion: '2025-11-25', capabilities: {}, clientInfo: { name: 'quasar-smoke', version: '1.1.0' },
  });
  assert.equal(init.serverInfo.name, live ? 'quasar-live' : 'quasar');
  child.stdin.write('{"jsonrpc":"2.0","method":"notifications/initialized"}\n');
  const { tools } = await request('tools/list');
  assert(tools.some(tool => tool.name === 'quasar_read'));
  assert(tools.some(tool => tool.name === 'quasar_write'));
  assert(tools.some(tool => tool.name === 'quasar_brief'));
  assert(tools.some(tool => tool.name === 'quasar_batch'));

  const health = await call('quasar_read', { path: '/api/health' });
  assert.equal(health.data.application, 'Quasar');
  const status = await call('quasar_status');
  assert.equal(status.target, live ? 'live' : 'disposable');
  assert(Array.isArray(status.saves));

  const { routes } = await call('quasar_routes');
  assert(routes.includes('GET /api/lab'));
  assert(routes.includes('POST /api/universe/clock/advance'));
  assert(!routes.some(route => route.includes('/publish/') || route.includes('notification')));

  // Route grouping and reflection-based contract inspection.
  const grouped = await call('quasar_routes', { grouped: true });
  assert(Array.isArray(grouped.groups) && grouped.groups.length > 0);
  assert(grouped.groups.some(g => g.prefix === '/api/universe/economy' && g.count > 0));

  const postContract = await call('quasar_routes', { path: 'POST /api/universe/spacecraft/command' });
  assert.equal(postContract.contracts.length, 1);
  assert.equal(postContract.contracts[0].method, 'POST');
  assert.equal(postContract.contracts[0].body.instanceId, 'string');
  assert.equal(postContract.contracts[0].body.operation, 'string');
  assert.equal(postContract.contracts[0].body.version, undefined);

  const getContract = await call('quasar_routes', { path: 'GET /api/lab/course-preview' });
  assert.equal(getContract.contracts.length, 1);
  assert(getContract.contracts[0].queryParams.some(p => p.name === 'destinationId' && p.required === true));
  assert(getContract.contracts[0].queryParams.some(p => p.name === 'shipId' && p.required === false));

  await call('quasar_read', { path: '/api/lab/../health' }, true);
  await call('quasar_read', { path: '/api/lab/%2e%2e/health' }, true);
  await call('quasar_read', { path: 'https://example.invalid/api/health' }, true);
  await call('quasar_read', { path: '/api/graph-studio/projects/example/publish/jobs' }, true);

  if (live) {
    assert(!routes.some(route => route.includes('/api/graph-studio')));
    await call('quasar_start', {}, true);
    assert.equal(typeof status.savedCampaigns, 'number');
    const savesBrief = await call('quasar_brief', { scope: 'saves' });
    assert.equal(savesBrief.scope, 'saves');
    assert(Array.isArray(savesBrief.saves));
    const batchLive = await call('quasar_batch', {
      requests: [
        { key: 'health', path: '/api/health', select: ['/application', '/status'] },
        { key: 'shellShape', path: '/api/shell/state', shape: true },
      ],
    });
    assert.equal(batchLive.results.health.data['/application'], 'Quasar');
    assert(batchLive.results.shellShape.shape._chars > 0);
    console.log('PASS: Live MCP handshake, contract describe, batch/brief, Tailscale health, and routing boundaries.');
  } else {
    assert(routes.includes('GET /api/graph-studio/projects'));
    assert.equal(status.legacy.hasCampaign, false);
    assert.equal(status.seeded.hasCampaign, false);

    await call('quasar_start', { displayName: 'MCP test Sol' });
    const started = await call('quasar_status');
    assert.equal(started.legacy.campaign.displayName, 'MCP test Sol');
    assert(started.saves.some(s => s.displayName === 'MCP test Sol'));
    const { instanceId, revision } = started.legacy;
    const read = (path, select, query, extra = {}) => call('quasar_read', { path, select, query, ...extra });

    // Test shape outline, wildcard tabular projection, equality filter, slice, and responseOmitted shape fallback.
    const labShape = await read('/api/lab', null, null, { shape: true });
    assert(labShape.shape._chars > 0);
    assert(labShape.shape.world);

    const labProjected = await read('/api/lab', [
      '/world/objects/*/{id,name,kind}',
      '/world/objects[id=planet-earth]/0/name',
      '/world/objects[0:2]/{id,name}',
      '/world/elapsedTicks',
    ]);
    assert.deepEqual(labProjected.data['/world/objects/*/{id,name,kind}'].columns, ['id', 'name', 'kind']);
    assert(labProjected.data['/world/objects/*/{id,name,kind}'].rows.length > 0);
    assert.equal(labProjected.data['/world/objects[id=planet-earth]/0/name'], 'Earth');
    assert.equal(labProjected.data['/world/objects[0:2]/{id,name}'].rows.length, 2);

    const omitted = await read('/api/lab', null, null, { maxChars: 1000 });
    assert.equal(omitted.responseOmitted, true);
    assert(omitted.chars > 1000);
    assert(omitted.shape && omitted.shape.world);

    // Test quasar_batch combining multiple reads in one turn.
    const batch = await call('quasar_batch', {
      requests: [
        { key: 'health', path: '/api/health', select: ['/application'] },
        { key: 'clock', path: '/api/lab', select: ['/revision', '/world/elapsedTicks'] },
        { key: 'outline', path: '/api/lab', shape: true },
      ],
    });
    assert.equal(batch.results.health.data['/application'], 'Quasar');
    assert.equal(batch.results.clock.data['/revision'], revision);
    assert(batch.results.outline.shape.world);

    // Test quasar_brief on legacy campaign.
    const legacyBrief = await call('quasar_brief', { scope: 'overview' });
    assert.equal(legacyBrief.family, 'legacy');
    assert.equal(legacyBrief.revision, revision);
    assert(legacyBrief.ships.length > 0);
    assert(legacyBrief.bodyCount > 0);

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
      family: 'legacy', instanceId, revision: commit.data['/revision'], seconds: 1, diff: true,
    });
    assert.equal(advanced.data['/running'], false);
    assert.equal(BigInt(advanced.data['/world/elapsedTicks']) - BigInt(before.data['/world/elapsedTicks']), 10_000_000n);
    assert.equal(advanced.delta.elapsedSeconds, 1);

    const legacyId = started.legacy.campaign.id;
    assert.equal((await call('quasar_resume', { campaignId: legacyId })).mode, 'attach-active');
    await call('quasar_start', { displayName: 'MCP alternate Sol', select: ['/instanceId', '/revision'] });
    const reloaded = await call('quasar_resume', { campaignId: legacyId });
    assert.equal(reloaded.mode, 'load-checkpoint');
    assert.equal(reloaded.session.campaign.id, legacyId);
    const reloadedCompact = await call('quasar_resume', { campaignId: legacyId, select: ['/revision', '/campaign/id'] });
    assert.equal(reloadedCompact.data['/campaign/id'], legacyId);

    const seedHex = '0000000000000000000000000000002a';
    const seeded = (await call('quasar_start', { family: 'seeded', seedHex })).data;
    assert.equal(seeded.seedHex, seedHex);
    assert(seeded.activeSystemIds.length > 0);

    // Test quasar_brief across seeded scopes.
    const seededOverview = await call('quasar_brief', { scope: 'overview' });
    assert.equal(seededOverview.family, 'seeded');
    assert(seededOverview.activeSystemIds.length > 0);
    const seededEng = await call('quasar_brief', { scope: 'engineering' });
    assert(seededEng.techGraphCount > 0);
    const seededFleet = await call('quasar_brief', { scope: 'fleet' });
    assert(Array.isArray(seededFleet.spacecraft));

    // Test seeded advance backwards compatibility + diff + select + until.
    const seededAdvance = await call('quasar_advance', {
      family: 'seeded', instanceId: seeded.instanceId, revision: seeded.revision, seconds: 60,
    });
    assert.equal(BigInt(seededAdvance.data.status.atTicks) - BigInt(seeded.atTicks), 600_000_000n);

    const seededAdvanceDiff = await call('quasar_advance', {
      family: 'seeded',
      instanceId: seeded.instanceId,
      revision: seededAdvance.data.status.revision,
      seconds: 120,
      select: ['/status/revision', '/status/atTicks'],
      diff: true,
    });
    assert.equal(seededAdvanceDiff.delta.elapsedSeconds, 120);
    assert(seededAdvanceDiff.data['/status/revision'] > seededAdvance.data.status.revision);

    const seededUntil = await call('quasar_advance', {
      family: 'seeded',
      instanceId: seeded.instanceId,
      revision: seededAdvanceDiff.data['/status/revision'],
      seconds: 300,
      until: 'anyEvent',
      stepSeconds: 150,
      select: ['/status/revision', '/status/atTicks'],
    });
    assert(seededUntil.delta.stepsExecuted >= 1);
    assert(seededUntil.delta.summary.elapsedSeconds > 0);

    await call('quasar_start', { family: 'seeded', displayName: 'MCP alternate universe' });
    const restoredUniverse = await call('quasar_resume', { campaignId: seeded.campaign.id });
    assert.equal(restoredUniverse.mode, 'load-checkpoint');
    assert.equal(restoredUniverse.session.seedHex, seedHex);
    console.log('PASS: MCP handshake, contract describe, wildcard/slice/shape queries, batch/brief, isolated Sol and seeded campaigns, preview/commit, stale revision, resume, and both clocks with diff/until.');
  }
} finally {
  child.stdin.end();
  try {
    const [exitCode] = await closed;
    assert.equal(exitCode, 0);
  } finally { clearTimeout(watchdog); }
}
