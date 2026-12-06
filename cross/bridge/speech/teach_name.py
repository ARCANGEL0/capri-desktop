from __future__ import annotations

import asyncio
import base64
import json
from pathlib import Path
import sys
import time
import uuid

from listen import message, parent_guard, verified_microphone
from name_listen import LocalDecoder, stdin_reader

LINES = 5


def emit(kind, **data):
    print(json.dumps({'event': kind, **data}), flush=True)


async def stop(process):
    if process is None or process.returncode is not None:
        return
    process.terminate()
    try:
        await asyncio.wait_for(process.wait(), 2)
    except asyncio.TimeoutError:
        process.kill()
        await process.wait()


async def main():
    parent_guard()
    reader = await stdin_reader()
    raw = await asyncio.wait_for(reader.readline(), 5)
    config = json.loads(raw) if raw and len(raw) <= 65536 else None
    if (not isinstance(config, dict) or set(config) != {'source', 'fingerprint', 'manifest', 'seconds'}
            or type(config['seconds']) is not int or not 3 <= config['seconds'] <= 30):
        raise ValueError('Invalid teaching configuration')
    await verified_microphone(config['source'], config['fingerprint'])
    worker = capture = None
    heard = 0

    def report(events):
        nonlocal heard
        for event in events:
            text = event.get('text')
            if event.get('event') == 'asr_final' and isinstance(text, str) and text.strip() and heard < LINES:
                heard += 1
                emit('heard', text=text.strip()[:200])

    try:
        worker = await asyncio.create_subprocess_exec(sys.executable, '-u', str(Path(__file__).with_name('asr_worker.py')),
            '--manifest', config['manifest'], stdin=asyncio.subprocess.PIPE, stdout=asyncio.subprocess.PIPE,
            stderr=asyncio.subprocess.DEVNULL, preexec_fn=parent_guard)
        ready = await message(worker.stdout)
        if not isinstance(ready, dict) or ready.get('event') != 'ready':
            raise ValueError('The local decoder did not warm')
        session = uuid.uuid4().hex
        decoder = LocalDecoder(worker, session)
        await decoder.send('start', session_id=session, wake=False)
        capture = await asyncio.create_subprocess_exec('pw-record', '--target', config['source'], '--rate', '16000',
            '--channels', '1', '--format', 's16', '--raw', '-',
            stdout=asyncio.subprocess.PIPE, stderr=asyncio.subprocess.DEVNULL, preexec_fn=parent_guard)
        emit('listening')
        deadline = time.monotonic() + config['seconds']
        while heard < LINES and time.monotonic() < deadline:
            pcm = await asyncio.wait_for(capture.stdout.readexactly(2560), 5)
            report(await decoder.send('audio', pcm=base64.b64encode(pcm).decode()))
        await stop(capture)
        capture = None
        if heard < LINES:
            report(await decoder.send('finish'))
    finally:
        await stop(capture)
        await stop(worker)
    emit('done', heard=heard)
    return 0


if __name__ == '__main__':
    try:
        raise SystemExit(asyncio.run(main()))
    except Exception as error:
        print(type(error).__name__ + ': ' + str(error), file=sys.stderr, flush=True)
        emit('error', message='Teaching stopped. Check the selected microphone and the local decoder setup.')
        raise SystemExit(1)
