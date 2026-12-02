import assert from 'node:assert/strict';
import { test } from 'node:test';
import { installBrowserEnvironment } from './browser-env.mjs';

installBrowserEnvironment();

const { batteryCharging, batteryDuration, batteryIcon, batteryPercent, batteryStatus, batteryThresholds } =
  await import('../../pack/src/core/battery.js');

const minutes = value => value * 60000;

test('the charge is rounded and kept between 0 and 100', () => {
  assert.equal(batteryPercent({ chargePercent: 54.6 }), 55);
  assert.equal(batteryPercent({ chargePercent: 140 }), 100);
  assert.equal(batteryPercent({ chargePercent: -3 }), 0);
  assert.equal(batteryPercent(null), 0);
});

test('charging is read from the flag or the state', () => {
  assert.equal(batteryCharging({ isCharging: true }), true);
  assert.equal(batteryCharging({ state: 'charging' }), true);
  assert.equal(batteryCharging({ state: 'discharging' }), false);
  assert.equal(batteryCharging(undefined), false);
});

test('the icon follows the level and the charger', () => {
  assert.equal(batteryIcon({ chargePercent: 25, isCharging: true }), 'battery_charging_30');
  assert.equal(batteryIcon({ chargePercent: 95, isCharging: true }), 'battery_charging_full');
  assert.equal(batteryIcon({ chargePercent: 100 }), 'battery_full');
  assert.equal(batteryIcon({ chargePercent: 40, state: 'full' }), 'battery_full');
  assert.equal(batteryIcon({ chargePercent: 8 }), 'battery_alert');
  assert.equal(batteryIcon({ chargePercent: 50 }), 'battery_3_bar');
  assert.equal(batteryIcon({ chargePercent: 94 }), 'battery_6_bar');
});

test('durations are shown in hours and minutes, and hidden when unknown', () => {
  assert.equal(batteryDuration(0), '');
  assert.equal(batteryDuration(Number.NaN), '');
  assert.equal(batteryDuration(minutes(45)), '45 min');
  assert.equal(batteryDuration(minutes(90)), '1 h 30 min');
  assert.equal(batteryDuration(minutes(125)), '2 h 05 min');
});

test('the status line describes charging, full and discharging batteries', () => {
  assert.equal(batteryStatus({ isCharging: true, chargePercent: 60, timeTillFull: minutes(30) }), 'Charging · Full in 30 min');
  assert.equal(batteryStatus({ isCharging: true, chargePercent: 60 }), 'Charging');
  assert.equal(batteryStatus({ state: 'full', chargePercent: 100 }), 'Charged');
  assert.equal(batteryStatus({ chargePercent: 70, timeTillEmpty: minutes(150) }), '2 h 30 min left');
  assert.equal(batteryStatus({ chargePercent: 70 }), 'On battery');
});

test('alerts fire at 20, 10 and 5 percent, highest first', () => {
  assert.deepEqual(batteryThresholds, [20, 10, 5]);
});
