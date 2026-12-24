'use strict';
// Add-on apps built from plain boxes, captured live on 2026-12-24: DominicDesignTeam's EFB 1.0.0 (Tan Son
// Nhat gate 14), Evaporate 2.1.1, AtmosphereMod 0.10.0, UTL Ride Advisor 6.4.819, FS24 Native Tonemapper
// 1.1.3 with its list of looks open. The capture could not see their listeners: data-h was added from each
// app's own code, so these read as live, with the debugger's getEventListeners (window.__gel). Evaporate
// and the tonemapper listen on one box around their whole page, their buttons having only a pointer cursor
// (data-ptr).
const { test } = require('node:test');
const assert = require('node:assert');
const { load, lines } = require('./run');

const APPS = ['addon-ddt', 'addon-evaporate', 'addon-atmosphere-haze', 'addon-atmosphere-presets', 'addon-utl', 'addon-dialog'];
function open(name, opts) {
  const p = load(name, Object.assign({ listeners: 'bound' }, opts));
  p.read = () => { p.A._dirty = true; return JSON.parse(p.A.scrape(p.window.__gel)).elements; };
  p.at = text => {
    const e = p.read().find(x => x.text === text);
    assert.ok(e, text + '\n in\n' + lines(p.read()).join('\n'));
    return e;
  };
  p.press = text => p.A.clickElement(p.at(text).idx, p.window.__gel);
  p.set = (text, value) => p.A.setValue(p.at(text).idx, value, p.window.__gel);
  return p;
}
const read = name => lines(open(name).read());
const has = (l, ...want) => { for (const w of want) assert.ok(l.includes(w), w + '\n in\n' + l.join('\n')); };

test('one listener for the whole page: its boxes are the buttons, never the page', () => {
  const p = open('addon-evaporate'), l = lines(p.read());
  has(l, 'static|Ground for', 'button|Real time', 'button|Report a problem', 'button|Slower');
  assert.equal(p.press('Real time'), true);
  assert.equal(p.window.__presses.length, 1, 'one click, which the page\'s own listener hears');
});

test('the one that is on of several choices says selected, never "Off (on)"', () => {
  has(read('addon-evaporate'), 'button|Sim date (selected)', 'button|Drying speed: Normal (selected)', 'button|Wet patches on snow: Normal',
    'button|Real Snow: On (selected)', 'button|Real Snow: Off', 'button|Big puddles: Damp (selected)');
  has(read('addon-atmosphere-haze'), 'button|Sky & Haze (selected)');
});

test('a button that is on by itself, with no other choice beside it, says on', () => {
  const p = open('addon-evaporate');
  const on = [...p.document.querySelectorAll('[data-on]')].find(e => e.textContent === 'Sim date');
  on.parentNode.removeChild(on.previousElementSibling);
  has(lines(p.read()), 'button|Sim date (on)');
});

test('DominicDesignTeam: both jetways and their steppers can be pressed', () => {
  const p = open('addon-ddt');
  has(lines(p.read()), 'button|L1 CONNECTED (connected)', 'button|L2 MSFS JETWAY - TAP TO TOGGLE', 'button|DIAG', 'button|HOOD 40%', 'button|MSFS jetway: L2 <>');
  assert.equal(p.press('L2 MSFS JETWAY - TAP TO TOGGLE'), true);
  assert.equal(p.window.__presses.length, 1);
  assert.match(p.window.__presses[0], /^click:L2/);
});

test('a bare minus or plus says what it steps, and its new value after a press, on the same node', () => {
  const p = open('addon-ddt');
  has(lines(p.read()), 'button|Decrease HOOD 40%', 'button|Increase HOOD 40%', 'button|Decrease PUSH 0.5 m', 'button|Increase PUSH 0.5 m');
  const before = p.at('Increase HOOD 40%');
  assert.equal(before.announceChange, true);
  [...p.document.querySelectorAll('.jw-mode')][0].textContent = 'HOOD 45%';
  assert.equal(p.at('Increase HOOD 45%').key, before.key);
});

test('a map\'s plus and minus, titled by the page, are no steppers', () => {
  has(read('addon-utl'), 'button|Zoom in', 'button|Zoom out');
});

test('a button repeated on every row says its row', () => {
  has(read('addon-atmosphere-presets'), 'button|AirborneGeek_V3: Load', 'button|AirborneGeek_V3: Delete', 'button|Import from a file');
  has(read('addon-atmosphere-haze'), 'button|Haze strength: What it does', 'button|Haze colour: Less', 'button|Haze colour: More');
});

test('a switch with no words, or only its state beside it, is a tick box named by its row', () => {
  const p = open('addon-atmosphere-haze'), l = lines(p.read());
  has(l, '/checkbox|AtmosphereMod=true', '/checkbox|Mod Atmosphere=true', '/checkbox|Haze from METAR=true',
    '/checkbox|Distant clouds fade creamy, not grey=false', '/checkbox|Real-world sky colours=true');
  assert.ok(!l.includes('static|On'), 'the state is the tick box\'s');
  const sw = p.read().find(e => e.text === 'Haze from METAR' && e.controlType).idx;
  assert.equal(p.A.setValue(sw, 'true', p.window.__gel), true);
  assert.equal(p.window.__presses.length, 0, 'already on: nothing pressed');
  const again = p.read().find(e => e.text === 'Haze from METAR' && e.controlType).idx;
  assert.equal(p.A.setValue(again, 'false', p.window.__gel), true);
  assert.deepEqual(p.window.__presses, ['click:']);
});

// AtmosphereMod 0.10.0's value row, as its AtmoUI.js builds it (valueBar, repeatButton): the bar takes its
// value from where the mouse goes down and moves; Less and More step at once and then keep stepping until a
// mouseup reaches the document, which they listen for only while held.
function valueRow(p, caption, v) {
  const doc = p.document, W = p.window;
  const label = [...doc.querySelectorAll('.label span')].find(e => e.textContent === caption);
  const row = label.closest('.row'), bar = row.querySelector('.bar'), clip = bar.querySelector('.bclip');
  const [t, left, right, b] = bar.getAttribute('data-rect').split(',').map(Number);
  const snap = x => Math.round(Math.max(v.min, Math.min(v.max, x)) / v.step) * v.step;
  const s = { value: v.value, held: 0, drags: 0, let: 0 };
  // While the METAR sets the value (v.metar), the row shows the METAR's, but for a bar being dragged.
  const show = dragging => {
    const x = v.metar !== undefined && !dragging ? v.metar : s.value;
    for (const e of bar.querySelectorAll('.btext')) e.textContent = v.format(x);
    clip.setAttribute('data-rect', [t, left, Math.round(left + (right - left) * (x - v.min) / (v.max - v.min)), b].join(','));
  };
  const change = (x, dragging) => { s.value = x; show(dragging); };
  const at = e => snap(v.min + Math.max(0, Math.min(1, (e.clientX - left) / (right - left))) * (v.max - v.min));
  bar.addEventListener('mousedown', e => {
    s.drags++;
    change(at(e), true);
    const move = m => change(at(m), true);
    const up = () => { s.let++; show(); doc.removeEventListener('mousemove', move); doc.removeEventListener('mouseup', up); };
    doc.addEventListener('mousemove', move); doc.addEventListener('mouseup', up);
  });
  row.querySelectorAll('.sbtn').forEach((btn, i) => btn.addEventListener('mousedown', () => {
    change(snap(s.value + (i ? 1 : -1) * v.step));
    s.held++;
    const stop = () => { s.held--; doc.removeEventListener('mouseup', stop); };
    doc.addEventListener('mouseup', stop);
  }));
  show();
  return s;
}
const STRENGTH = { min: 0, max: 200, step: 5, value: 100, format: x => x + ' %' };

test('AtmosphereMod: a value bar is a slider that takes a typed value, never a button pressed at its middle', () => {
  const p = open('addon-atmosphere-haze'), s = valueRow(p, 'Haze strength', STRENGTH);
  const l = lines(p.read());
  has(l, '/text|Haze strength (slider)=100 %', '/text|Haze layer top (slider)=1.5 km', '/text|Haze colour (slider)=0.4 humid white');
  assert.ok(!l.some(x => /^button\|.*100 %/.test(x)), 'no button to press it by');
  assert.equal(p.set('Haze strength (slider)', '130'), true);
  assert.equal(s.value, 130);
  assert.equal(p.at('Haze strength (slider)').value, '130 %');
  assert.equal(p.set('Haze strength (slider)', '-5'), true);
  assert.equal(s.value, 125, '"-5" is from where it is');
  assert.equal(p.set('Haze strength (slider)', 'much'), false);
  assert.equal(s.value, 125);
  assert.deepEqual([s.drags, s.let], [2, 2], 'one drag per typed value, let go');
});

test('AtmosphereMod: a value the METAR sets still takes the pilot\'s own, in one drag', () => {
  const p = open('addon-atmosphere-haze');
  const s = valueRow(p, 'Haze layer top', { min: 0.5, max: 6, step: 0.1, value: 1, metar: 1.5, format: x => x.toFixed(1) + ' km' });
  assert.equal(p.set('Haze layer top (slider)', '3.2'), true);
  assert.equal(s.value.toFixed(1), '3.2');
  assert.equal(p.at('Haze layer top (slider)').value, '1.5 km', 'the row goes on showing the METAR\'s');
  assert.deepEqual([s.drags, s.let], [1, 1]);
});

test('a value bar whose words do not follow it is let go where it stood, and the set refused', () => {
  const p = open('addon-atmosphere-haze'), at = [];
  const bar = [...p.document.querySelectorAll('.bar')][0];
  let held = 0;
  bar.addEventListener('mousedown', e => { held++; at.push(e.clientX); });
  p.document.addEventListener('mousemove', e => { if (held) at.push(e.clientX); });
  p.document.addEventListener('mouseup', () => held--);
  assert.equal(p.set('Haze strength (slider)', '130'), false);
  assert.equal(held, 0);
  assert.equal(Math.round(at[at.length - 1]), 407, 'back at half, where it stood');
});

test('AtmosphereMod: Less and More step once and are let go', () => {
  for (const hook of [false, true]) {              // seen by getEventListeners, or by the reader's own hook
    const p = open('addon-atmosphere-haze', { hook });
    const s = valueRow(p, 'Haze strength', STRENGTH);
    const gel = p.window.__gel, ups = [];
    if (!hook) {                                    // the debugger's answer for the document itself
      const add = p.document.addEventListener.bind(p.document), rem = p.document.removeEventListener.bind(p.document);
      p.document.addEventListener = (t, f) => { if (t === 'mouseup') ups.push(f); add(t, f); };
      p.document.removeEventListener = (t, f) => { if (t === 'mouseup') ups.splice(ups.indexOf(f), 1); rem(t, f); };
      p.window.__gel = el => el === p.document ? { mouseup: ups.slice() } : el.getAttribute ? gel(el) : {};
    } else {
      p.window.__gel = el => el.getAttribute ? gel(el) : {};
    }
    assert.equal(p.press('Haze strength: More'), true);
    assert.equal(s.value, 105);
    assert.equal(s.held, 0, 'left pressed, it would run to the end of its range');
    assert.equal(p.press('Haze strength: Less'), true);
    assert.equal(s.value, 100);
    assert.equal(s.held, 0);
  }
});

test('a lone mousedown listener that holds nothing still gets the mousedown alone', () => {
  const p = load('atlas-route-string', { hook: true }), el = p.document.createElement('div'), seen = [];
  el.addEventListener('mousedown', () => seen.push('down'));
  p.document.addEventListener('mouseup', () => seen.push('up'));       // listening before the press
  p.document.body.appendChild(el);
  p.A.press(el);
  assert.deepEqual(seen, ['down']);
});

test('UTL: a web page\'s own tick box and list', () => {
  const p = open('addon-utl'), els = p.read(), l = lines(els);
  has(l, '/checkbox|Taller profile=false', '/checkbox|Follow aircraft=false');
  assert.ok(!l.includes('static|Taller profile'), 'its label is read with it');
  const list = els.find(e => e.controlType === 'select');
  assert.equal(list.value, 'Now');
  let told = 0;
  p.A.find(list.idx).addEventListener('change', () => told++);
  assert.equal(p.A.setValue(list.idx, list.options[1]), true);
  assert.equal(p.A.find(list.idx).selectedIndex, 1);
  assert.equal(told, 1);
  assert.equal(p.A.setValue(list.idx, 'No such time'), false);
});

test('an open dialog is read first, its name as an alert, and the page it covers after it', () => {
  const els = open('addon-dialog').read(), l = lines(els), at = l.indexOf('alert|Choose a tone mapper');
  assert.equal(at, 1, l.slice(0, 5).join('\n'));
  assert.equal(els[at].live, 'assertive');
  assert.ok(l.indexOf('button|Natural eye (selected)') < l.indexOf('button|FS24 default'));
  assert.equal(l.filter(x => x === 'button|Custom curve').length, 1, 'read once');
  has(l, 'button|Eye simulation');
  const p = open('addon-dialog');
  assert.equal(p.press('FS24 default'), true);
  assert.equal(p.window.__presses.filter(x => x.startsWith('click:')).length, 1, 'one click');
  assert.equal(p.window.__presses.length, 1, 'and nothing else, though the page\'s box also listens to mousedown');
});

test('nothing that can be pressed or set is nameless', () => {
  for (const f of APPS) for (const e of open(f).read()) assert.ok(e.text && !/^[-+]$/.test(e.text) || !e.clickable && !e.controlType, f + ' ' + JSON.stringify(e));
});
