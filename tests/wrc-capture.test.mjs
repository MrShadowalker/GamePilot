import test from 'node:test'
import assert from 'node:assert/strict'
import dgram from 'node:dgram'
import { EventEmitter } from 'node:events'
import fs from 'node:fs'
import os from 'node:os'
import path from 'node:path'

test('WRC loopback settings, late packets and stage boundary without opening a socket', async t => {
  const folder = fs.mkdtempSync(path.join(os.tmpdir(), 'gp-wrc-'))
  const file = path.join(folder, 'stage.wrcbin')
  const args = process.argv
  const before = process.listeners('SIGINT')
  t.after(() => {
    process.argv = args
    for (const f of process.listeners('SIGINT')) if (!before.includes(f)) process.off('SIGINT', f)
    fs.unlinkSync(file)
    fs.rmdirSync(folder)
  })
  process.argv = [args[0], 'capture.mjs', '20778', file]
  const socket = new EventEmitter()
  let closed = false
  socket.close = () => { closed = true }
  socket.bind = options => assert.deepEqual(options, { address: '127.0.0.1', port: 20778, exclusive: true })
  t.mock.method(dgram, 'createSocket', () => socket)
  await import('../tools/Wrc/capture.mjs')
  function send(uid, time) {
    const packet = Buffer.alloc(237)
    packet.writeBigUInt64LE(BigInt(uid))
    packet.writeFloatLE(time, 217)
    packet.writeDoubleLE(1500, 229)
    socket.emit('message', packet)
    return packet
  }
  const first = send(10, 1)
  send(10, 1)
  send(9, .9)
  const next = send(11, 1.1)
  send(12, 0)
  assert.ok(closed)
  assert.deepEqual(fs.readFileSync(file), Buffer.concat([first, next]))
})
