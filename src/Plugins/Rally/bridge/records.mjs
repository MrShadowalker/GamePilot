// Optional integration for the standalone Node recorder. No timers, network or writes.
import {readFileSync, readdirSync, statSync} from 'node:fs'
import {join,basename} from 'node:path'

export function confirmedDriver(directory) {
  try {
    const value = readFileSync(join(directory, 'driver.txt'), 'utf8').trim()
    if (value === 'a' || value === 'b') return value
  } catch { /* An unlabelled session has no owner. */ }
}

export function identifyRun(directory, metrics) {
  return {...metrics, id: confirmedDriver(directory) ?? '?', name: basename(directory)}
}

export function describeRun(metrics, context, stageLabel) {
  const result = {...metrics, stageName: stageLabel(metrics.stage)}
  const fields = [context?.car, context?.conditions, context?.controls]
  if (fields.every(value => typeof value === 'string' && value.trim())) {
    result.context = fields.join(' · ')
  }
  return result
}

export function reportIndex(root, cache, {evaluateDir, readContext, stageLabel}) {
  const entries = []
  for (const folder of readdirSync(root, {withFileTypes: true})) {
    if (!folder.isDirectory() || !/^20\d\d-/.test(folder.name)) continue
    const directory = join(root, folder.name)
    try {
      const meta = JSON.parse(readFileSync(join(directory, 'run.json'), 'utf8').replace(/^\uFEFF/, ''))
      if (!meta || meta.frames < 30 || (!meta.reason && meta.endDistance < meta.length - 2)) continue
      const inputs = ['run.json', 'driver.txt', 'context.json', 'packets.bin', 'racenet.json']
      const sig = folder.name + inputs.map(file => statSync(join(directory, file), {throwIfNoEntry:false})?.mtimeMs ?? 0).join('/')
      let entry = cache.get(directory)
      if (entry?.sig !== sig) {
        entry = {sig, r: describeRun(evaluateDir(directory), readContext(directory), stageLabel)}
        cache.set(directory, entry)
      }
      entries.push(entry)
    } catch { /* Retry incomplete or changing metadata on the next refresh. */ }
  }
  return entries.sort((left, right) => right.r.start - left.r.start)
}
