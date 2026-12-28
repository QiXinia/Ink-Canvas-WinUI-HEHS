import assert from 'node:assert/strict';
import test from 'node:test';
import { easyTierNetworkChoices, easyTierRoutePermits } from '../harmony/entry/src/main/ets/pages/EasyTierRoutePolicy.ts';
import { parseInkCastInvitation } from '../harmony/entry/src/main/ets/pages/InkCastWire.ts';
import { loadAdapter } from './node/arkts-adapter.mjs';

const network = { id: 107, interfaceName: 'tun3', vpn: true, addresses: [{ address: '10.99.8.4', prefix: 24 }],
  routes: [{ interfaceName: 'tun3', destination: { address: '10.99.8.0', prefix: 24 }, defaultRoute: false, excluded: false }] };

test('explicit EasyTier selection needs a live VPN handle, local address and matching private route', () => {
  const [chosen] = easyTierNetworkChoices([network]);
  assert.ok(chosen);
  assert.equal(easyTierRoutePermits(network, chosen, '10.99.8.25'), true);
  assert.equal(easyTierRoutePermits(network, chosen, '10.99.8.4'), false);
  assert.equal(easyTierRoutePermits(network, chosen, '10.99.9.25'), false);
  assert.equal(easyTierRoutePermits(network, chosen, '8.8.8.8'), false);
  assert.equal(easyTierRoutePermits({ ...network, id: 108 }, chosen, '10.99.8.25'), false);
  assert.equal(easyTierRoutePermits({ ...network, interfaceName: 'tun4' }, chosen, '10.99.8.25'), false);
  assert.equal(easyTierRoutePermits({ ...network, addresses: [] }, chosen, '10.99.8.25'), false);
  const peerAddress = { address: '10.99.8.25', prefix: 32 };
  assert.equal(easyTierRoutePermits({ ...network, addresses: [...network.addresses, peerAddress] }, chosen, '10.99.8.25'), false);
  assert.equal(easyTierRoutePermits(network, chosen, '10.99.8.25', [peerAddress.address]), false);
  assert.equal(easyTierRoutePermits({ ...network, vpn: false }, chosen, '10.99.8.25'), false);
  assert.deepEqual(easyTierNetworkChoices([{ ...network, vpn: false }]), []);
});

test('EasyTier does not accept default, out-of-interface or more-specific excluded routes', () => {
  const [chosen] = easyTierNetworkChoices([network]);
  const routes = [{ ...network.routes[0], defaultRoute: true, destination: { address: '0.0.0.0', prefix: 0 } }];
  assert.equal(easyTierRoutePermits({ ...network, routes }, chosen, '10.99.8.25'), false);
  assert.equal(easyTierRoutePermits({ ...network, routes: [{ ...network.routes[0], interfaceName: 'wlan0' }] },
    chosen, '10.99.8.25'), false);
  const onWifi = { ...network.routes[0], interfaceName: 'wlan0' };
  assert.equal(easyTierRoutePermits({ ...network, routes: [...network.routes, onWifi] }, chosen, '10.99.8.25'), false);
  assert.equal(easyTierRoutePermits({ ...network, routes: [...network.routes, { ...onWifi,
    destination: { address: '10.99.8.25', prefix: 32 } }] }, chosen, '10.99.8.25'), false);
  const fractional = { ...onWifi, destination: { address: '10.99.8.25', prefix: 31.5 } };
  assert.equal(easyTierRoutePermits({ ...network, routes: [...network.routes, fractional] }, chosen, '10.99.8.25'), false);
  const excluded = { ...network.routes[0], destination: { address: '10.99.8.25', prefix: 32 }, excluded: true };
  assert.equal(easyTierRoutePermits({ ...network, routes: [...network.routes, excluded] }, chosen, '10.99.8.25'), false);
  assert.equal(easyTierRoutePermits({ ...network, routes: [...network.routes, excluded] }, chosen, '10.99.8.26'), true);
  assert.deepEqual(easyTierNetworkChoices([{ ...network, routes }]), []);
});

test('the VPN policy limits invitations to RFC1918 addresses and excludes LAN loopback', () => {
  const now = 1000;
  const pair = address => `INKCAST2|lab|${address}|2048|${now + 20000}|${'a'.repeat(32)}|${'b'.repeat(256)}`;
  assert.equal(parseInkCastInvitation(pair('10.99.8.4'), now).address, '10.99.8.4');
  assert.equal(parseInkCastInvitation(pair('10.99.8.4'), now, true).address, '10.99.8.4');
  assert.equal(parseInkCastInvitation(pair('192.168.1.12'), now).presentation, 'lab');
  assert.throws(() => parseInkCastInvitation(pair('127.0.0.1'), now, true));
  assert.throws(() => parseInkCastInvitation(pair('8.8.8.8'), now, true));
  assert.throws(() => parseInkCastInvitation(pair('100.99.8.4'), now, true));
  assert.throws(() => parseInkCastInvitation(pair('100.99.8.4'), now));
});

const { EasyTierNetworkGuard, easyTierNetworks } = await loadAdapter(
  new URL('../harmony/entry/src/main/ets/pages/EasyTierNetwork.ets', import.meta.url), {
    '@kit.NetworkKit': `export const connection = {
      NetBearType: { BEARER_VPN: 4 }, NetCap: { NET_CAPABILITY_NOT_VPN: 15 },
      getAllNets: async () => [globalThis.easyTierKit.handle, ...globalThis.easyTierKit.otherHandles],
      getNetCapabilities: async () => ({ bearerTypes: [4] }),
      getConnectionProperties: async handle => handle.netId === globalThis.easyTierKit.handle.netId ?
        globalThis.easyTierKit.properties : globalThis.easyTierKit.otherProperties,
      createNetConnection: () => globalThis.easyTierKit.watch
    };
    export const socket = {
      constructTCPSocketInstance: () => globalThis.easyTierKit.tcp,
      constructTLSSocketInstance: (tcp) => { globalThis.easyTierKit.events.push(['upgrade', tcp]); return {}; }
    };`
  });

function nativeMock() {
  const events = [];
  const callbacks = new Map();
  const tcp = {
    bind: async address => events.push(['bind local', address]),
    connect: async address => events.push(['connect TCP', address]),
    close: async () => events.push(['close TCP'])
  };
  const handle = { netId: 107, bindSocket: async socket => events.push(['bind VPN', socket]) };
  const watch = { on: (name, callback) => callbacks.set(name, callback), register: callback => callback(),
    unregister: callback => { callbacks.clear(); events.push(['unregister']); callback(); } };
  const properties = { interfaceName: 'tun3', linkAddresses: [{ address: { address: '10.99.8.4' }, prefixLength: 24 }],
    routes: [{ interface: 'tun3', destination: { address: { address: '10.99.8.0' }, prefixLength: 24 }, isDefaultRoute: false }] };
  return { tcp, handle, watch, callbacks, properties, events, otherHandles: [], otherProperties: null };
}

test('native EasyTier binds the selected socket before connecting and revokes it on route loss', async () => {
  const mock = nativeMock();
  globalThis.easyTierKit = mock;
  let guard;
  try {
    const [selected] = await easyTierNetworks();
    let losses = 0;
    guard = new EasyTierNetworkGuard(selected, '10.99.8.25');
    await guard.open(2048, () => { losses++; });
    assert.deepEqual(mock.events.map(event => event[0]), ['bind local', 'bind VPN', 'connect TCP', 'upgrade']);
    assert.equal(mock.events[0][1].address, '10.99.8.4');
    assert.equal(mock.events[2][1].address.address, '10.99.8.25');
    mock.callbacks.get('netLost')({ netId: 106 });
    assert.equal(losses, 0);
    mock.callbacks.get('netLost')({ netId: 107 });
    assert.equal(losses, 1);
    assert.equal(mock.callbacks.size, 0);
    assert.equal(await guard.verified(), false);
  } finally {
    guard?.close();
    delete globalThis.easyTierKit;
  }
});

test('native EasyTier never upgrades or substitutes another socket when the private route disappears during dialing', async () => {
  const mock = nativeMock();
  globalThis.easyTierKit = mock;
  let guard;
  try {
    const [selected] = await easyTierNetworks();
    mock.tcp.connect = async () => { mock.properties.routes = []; mock.events.push(['connect TCP']); };
    guard = new EasyTierNetworkGuard(selected, '10.99.8.25');
    await assert.rejects(() => guard.open(2048, () => {}));
    guard.close();
    assert.deepEqual(mock.events.map(event => event[0]), ['bind local', 'bind VPN', 'connect TCP', 'unregister', 'close TCP']);
  } finally {
    guard?.close();
    delete globalThis.easyTierKit;
  }
});

test('native EasyTier refuses an oversized route table and local addresses on any VPN', async () => {
  const mock = nativeMock();
  globalThis.easyTierKit = mock;
  let guard;
  try {
    const [selected] = await easyTierNetworks();
    const originalRoutes = mock.properties.routes;
    mock.properties.routes = [...new Array(512).fill(originalRoutes[0]), { ...originalRoutes[0], isExcludedRoute: true }];
    assert.deepEqual(await easyTierNetworks(), []);
    guard = new EasyTierNetworkGuard(selected, '10.99.8.25');
    await assert.rejects(() => guard.open(2048, () => {}));
    guard.close();
    mock.properties.routes = originalRoutes;
    mock.otherHandles = [{ netId: 108 }];
    mock.otherProperties = { interfaceName: 'tun4', routes: [], linkAddresses: [
      { address: { address: '10.99.5.12' }, prefixLength: 24 },
      { address: { address: '10.99.8.25' }, prefixLength: 32 }
    ] };
    guard = new EasyTierNetworkGuard(selected, '10.99.8.25');
    await assert.rejects(() => guard.open(2048, () => {}));
    assert.deepEqual(mock.events, []);
  } finally {
    guard?.close();
    delete globalThis.easyTierKit;
  }
});
