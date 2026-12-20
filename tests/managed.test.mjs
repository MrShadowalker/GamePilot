import { test } from 'node:test'
import assert from 'node:assert/strict'
import { PassThrough } from 'node:stream'
import { EventEmitter, once } from 'node:events'
import { attachManagedRecorder } from '../src/Plugins/Rally/bridge/managed.mjs'

for (const reason of ['end', 'error', 'close']) {
  test('managed recorder shutdown via ' + reason, async () => {
    const input = new PassThrough()
    const socket = new EventEmitter()
    let stops = 0, watchers = 0
    attachManagedRecorder('fixture', socket, () => { stops++; socket.emit('close') }, input,
      (exe, args, options) => {
        assert.equal(exe, process.execPath)
        assert.deepEqual(args, ['training-report.mjs', '--watch'])
        assert.deepEqual(options, { cwd: 'fixture', windowsHide: true, stdio: 'ignore' })
        return { unref() { watchers++ } }
      })
    assert.equal(stops, 0)
    if (reason === 'end') {
      const done = once(input, 'close')
      input.end()
      await done
    } else if (reason === 'error') input.emit('error', new Error('pipe closed'))
    else socket.emit('close')
    input.emit('end')
    assert.equal(input.destroyed, true)
    assert.equal(stops, reason === 'close' ? 0 : 1)
    assert.equal(watchers, 1)
  })
}
