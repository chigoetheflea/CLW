import { spawn, spawnSync } from 'node:child_process';
import { existsSync } from 'node:fs';
import { join } from 'node:path';
import { createInterface } from 'node:readline';
import { parseArgs } from 'node:util';
import { setTimeout as delay } from 'node:timers/promises';

const WEEK_MINUTES = 7 * 24 * 60;
const SHUTDOWN_MS = 2500;
const stop = new AbortController();
process.once('SIGINT', () => stop.abort());
process.once('SIGTERM', () => stop.abort());

function defaultCodex() {
  const npmBinary = join(process.env.APPDATA ?? '', 'npm', 'node_modules', '@openai',
    'codex', 'node_modules', '@openai', 'codex-win32-x64', 'vendor',
    'x86_64-pc-windows-msvc', 'bin', 'codex.exe');
  return existsSync(npmBinary) ? npmBinary : 'codex.exe';
}

function boundedInteger(value, name, min, max) {
  const number = Number(value);
  if (!Number.isInteger(number) || number < min || number > max) {
    throw new Error(`--${name}: expected an integer in [${min}, ${max}].`);
  }
  return number;
}

function localIso(date) {
  const offset = -date.getTimezoneOffset();
  const absolute = Math.abs(offset);
  const pad = (number) => String(number).padStart(2, '0');
  const wallTime = new Date(date.getTime() + offset * 60_000).toISOString().slice(0, -1);
  return `${wallTime}${offset < 0 ? '-' : '+'}${pad(Math.floor(absolute / 60))}:${pad(absolute % 60)}`;
}

function normalizeWindow(window, slot) {
  const used = window.usedPercent;
  const minutes = window.windowDurationMins;
  const reset = new Date(Number.isSafeInteger(window.resetsAt) ? window.resetsAt * 1000 : NaN);
  const usedPercent = Number.isFinite(used) && used >= 0 ? used : null;
  const durationMinutes = Number.isSafeInteger(minutes) && minutes > 0 ? minutes : null;
  return {
    slot,
    durationMinutes,
    usedPercent,
    remainingPercent: usedPercent === null ? null : Math.max(0, 100 - usedPercent),
    resetsAtUtc: Number.isFinite(reset.getTime()) ? reset.toISOString() : null,
    resetsAtLocal: Number.isFinite(reset.getTime()) ? localIso(reset) : null,
  };
}

function normalize(result, account) {
  const snapshots = new Map(Object.entries(result.rateLimitsByLimitId ?? {})
    .filter(([, snapshot]) => snapshot && typeof snapshot === 'object'));
  const fallback = result.rateLimits;
  if (fallback && typeof fallback === 'object') {
    const id = fallback.limitId ?? (snapshots.has('codex') ? 'codex' : null);
    if (!snapshots.has(id)) snapshots.set(id, fallback);
  }
  if (snapshots.size === 0) throw new Error('App Server returned no limit groups.');

  const groups = Array.from(snapshots, ([id, snapshot]) => {
    const windows = ['primary', 'secondary'].filter((slot) => snapshot[slot])
      .map((slot) => normalizeWindow(snapshot[slot], slot));
    const weeklyWindow = windows.find((window) => window.durationMinutes === WEEK_MINUTES) ?? null;
    const shortWindow = windows.filter((window) => window.durationMinutes > 0 &&
      window.durationMinutes < WEEK_MINUTES)
      .sort((left, right) => left.durationMinutes - right.durationMinutes)[0] ?? null;
    const spend = snapshot.individualLimit;
    return {
      id,
      name: snapshot.limitName ?? null,
      normalModelSlug: snapshot.normalModelSlug ?? null,
      planType: snapshot.planType ?? null,
      rateLimitReachedType: snapshot.rateLimitReachedType ?? null,
      spendControlReached: snapshot.spendControlReached ?? null,
      individualLimit: spend ? {
        unit: spend.unit ?? null,
        used: spend.used ?? null,
        limit: spend.limit ?? null,
        remainingPercent: spend.remainingPercent ?? null,
      } : null,
      credits: snapshot.credits ? {
        hasCredits: snapshot.credits.hasCredits ?? null,
        unlimited: snapshot.credits.unlimited ?? null,
        balance: snapshot.credits.balance ?? null,
      } : null,
      shortWindow,
      weeklyWindow,
      windows,
    };
  });
  const main = groups.find((group) => group.id === 'codex') ?? groups.find((group) => group.id === null);
  const now = new Date();
  return {
    authType: account.type,
    planType: account.planType ?? main?.planType ?? null,
    retrievedAtUtc: now.toISOString(),
    retrievedAtLocal: localIso(now),
    timeZone: Intl.DateTimeFormat().resolvedOptions().timeZone,
    resetCreditsAvailable: result.rateLimitResetCredits?.availableCount ?? null,
    groups,
  };
}

function printReport(report) {
  const show = (value) => value ?? 'unavailable';
  const percent = (value) => value === null ? 'unavailable' : `${value}%`;
  console.log(`Account: ${report.authType}, plan: ${show(report.planType)}`);
  console.log(`Last successful retrieval: ${report.retrievedAtLocal} (${report.timeZone})`);
  if (report.resetCreditsAvailable !== null) console.log(`Available resets: ${report.resetCreditsAvailable}`);
  for (const group of report.groups) {
    console.log(`\n${show(group.id)}${group.name ? ` (${group.name})` : ''}`);
    if (!group.shortWindow) console.log('  Short window: unavailable');
    if (!group.weeklyWindow) console.log('  Weekly window: unavailable');
    for (const window of group.windows) {
      const label = window === group.weeklyWindow ? 'Weekly' : window === group.shortWindow ? 'Short' : window.slot;
      console.log(`  ${label}: ${show(window.durationMinutes)} min, ${percent(window.usedPercent)} used, ${percent(window.remainingPercent)} remaining, reset ${show(window.resetsAtLocal)}`);
    }
    if (group.credits) {
      console.log(`  Credits: available ${show(group.credits.hasCredits)}, unlimited ${show(group.credits.unlimited)}, balance ${show(group.credits.balance)}`);
    }
    if (group.individualLimit) {
      const { unit, used, limit, remainingPercent } = group.individualLimit;
      console.log(`  Spend control: ${show(used)} / ${show(limit)} (${show(unit)}), ${percent(remainingPercent)} remaining`);
    }
    if (group.rateLimitReachedType) console.log(`  Limit status: ${group.rateLimitReachedType}`);
  }
}

function rpcError(method, error) {
  // Avoid printing arbitrary messages or data from the server.
  const message = typeof error.message === 'string' ? error.message : '';
  const code = Number.isInteger(error.code) ? error.code : 'unknown';
  let reason = 'request failed';
  if (code === -32601) reason = 'method unavailable in this CLI version';
  else if (/\b401\b|unauthori[sz]ed|authentication required/i.test(message)) reason = 'ChatGPT authorization rejected';
  else if (/\b403\b|forbidden/i.test(message)) reason = 'access denied';
  else if (/\b429\b|too many requests/i.test(message)) reason = 'too many requests';
  else if (/timed?\s*out|timeout/i.test(message)) reason = 'upstream timeout';
  else if (/connect|network|sending request|dns/i.test(message)) reason = 'upstream connection failed';
  return new Error(`${method}: ${reason} (RPC ${code}).`);
}

async function observe(codexPath, count, intervalMs, timeoutMs, json) {
  const child = spawn(codexPath, ['app-server'], {
    stdio: ['pipe', 'pipe', 'ignore'],
    windowsHide: true,
  });
  const lines = createInterface({ input: child.stdout, crlfDelay: Infinity });
  let pending;
  let terminalError;
  let nextId = 0;
  let closed = false;
  function fail(error) {
    terminalError ??= error;
    pending?.reject(terminalError);
  }
  const completion = new Promise((resolve) => child.once('close', (code) => {
    closed = true;
    fail(new Error(`App Server closed (exit ${code ?? 'unknown'}).`));
    resolve();
  }));
  child.once('error', () => fail(new Error('Cannot start codex.exe. Check --codex-path and permissions.')));
  child.stdin.on('error', () => fail(new Error('Cannot write to App Server stdin.')));
  child.stdout.on('error', () => fail(new Error('Cannot read App Server stdout.')));
  const cancel = () => fail(new Error('Cancelled.'));
  stop.signal.addEventListener('abort', cancel, { once: true });

  lines.on('line', (line) => {
    if (!line.trim()) return;
    let response;
    try {
      response = JSON.parse(line);
    } catch {
      fail(new Error('App Server returned invalid JSONL.'));
      return;
    }
    if (response?.method && response.id !== undefined) {
      fail(new Error('App Server requested host interaction. Check the existing Codex sign-in.'));
      return;
    }
    if (!pending || response?.id !== pending.id) return;
    if (response.error) pending.reject(rpcError(pending.method, response.error));
    else if (response.result && typeof response.result === 'object') pending.resolve(response.result);
    else pending.reject(new Error('App Server response has no result.'));
  });

  function send(message) {
    child.stdin.write(`${JSON.stringify(message)}\n`);
  }

  async function request(method, params) {
    if (terminalError) throw terminalError;
    const id = ++nextId;
    let timer;
    try {
      return await new Promise((resolve, reject) => {
        pending = { id, method, resolve, reject };
        timer = setTimeout(() => reject(new Error(`${method}: timed out after ${timeoutMs / 1000} s.`)), timeoutMs);
        send({ id, method, params });
      });
    } finally {
      clearTimeout(timer);
      pending = undefined;
    }
  }

  try {
    await request('initialize', { clientInfo: { name: 'codex_limits_viewer', version: '0.1.0' } });
    send({ method: 'initialized' });
    const { account } = await request('account/read', { refreshToken: false });
    if (!account) throw new Error('App Server found no signed-in Codex account.');
    if (account.type !== 'chatgpt') throw new Error('This App Server account lacks ChatGPT sign-in.');
    for (let index = 0; index < count; index += 1) {
      if (index > 0) await delay(intervalMs, undefined, { signal: stop.signal });
      const report = normalize(await request('account/rateLimits/read'), account);
      if (json) console.log(JSON.stringify(report));
      else printReport(report);
    }
  } finally {
    stop.signal.removeEventListener('abort', cancel);
    child.stdin.end();
    const shutdown = new AbortController();
    try {
      await Promise.race([completion, delay(SHUTDOWN_MS, undefined, { signal: shutdown.signal })]);
      if (!closed && child.pid) {
        spawnSync('taskkill.exe', ['/PID', String(child.pid), '/T', '/F'], {
          stdio: 'ignore', windowsHide: true, timeout: SHUTDOWN_MS,
        });
        if (child.exitCode === null && child.signalCode === null) child.kill();
        await Promise.race([completion, delay(SHUTDOWN_MS, undefined, { signal: shutdown.signal })]);
      }
    } finally {
      shutdown.abort();
      lines.close();
      child.stdout.destroy();
    }
    if (!closed) throw new Error('Could not confirm App Server process shutdown.');
  }
}

async function main() {
  const { values } = parseArgs({ options: {
    json: { type: 'boolean' },
    help: { type: 'boolean', short: 'h' },
    'codex-path': { type: 'string' },
    count: { type: 'string', default: '1' },
    interval: { type: 'string', default: '15' },
    timeout: { type: 'string', default: '20' },
  } });
  if (values.help) {
    console.log('node codex-rate-limits.mjs [--json] [--codex-path PATH_TO_EXE] [--count N] [--interval SECONDS] [--timeout SECONDS]');
    return;
  }
  const count = boundedInteger(values.count, 'count', 1, 100);
  const intervalMs = boundedInteger(values.interval, 'interval', 1, 3600) * 1000;
  const timeoutMs = boundedInteger(values.timeout, 'timeout', 1, 300) * 1000;
  await observe(values['codex-path'] ?? defaultCodex(), count, intervalMs, timeoutMs, values.json);
}

main().catch((error) => {
  console.error(stop.signal.aborted ? 'Cancelled.' : error.message);
  process.exitCode = stop.signal.aborted ? 130 : 1;
});
