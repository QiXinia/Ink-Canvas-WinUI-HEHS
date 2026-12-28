import { connection, socket } from '@kit.NetworkKit';
import { easyTierNetworkChoices, easyTierRoutePermits } from './EasyTierRoutePolicy';
import type { EasyTierAddress, EasyTierChoice, EasyTierNetwork, EasyTierNetworkRoute } from './EasyTierRoutePolicy';
import type { InkCastBoundRoute } from './InkCastTransport';

function address(item: connection.LinkAddress): EasyTierAddress {
  return { address: item.address.address, prefix: item.prefixLength };
}

function vpnCapabilities(capabilities: connection.NetCapabilities): boolean {
  return capabilities.bearerTypes.includes(connection.NetBearType.BEARER_VPN) &&
    capabilities.networkCap?.includes(connection.NetCap.NET_CAPABILITY_NOT_VPN) !== true;
}

function snapshot(handle: connection.NetHandle, properties: connection.ConnectionProperties, vpn: boolean): EasyTierNetwork {
  if (properties.linkAddresses.length > 32 || properties.routes.length > 512) throw new Error('EasyTier network table exceeds limits');
  return { id: handle.netId, interfaceName: properties.interfaceName, vpn: vpn,
    addresses: properties.linkAddresses.map((item: connection.LinkAddress): EasyTierAddress => address(item)),
    routes: properties.routes.map((route: connection.RouteInfo): EasyTierNetworkRoute => ({
      interfaceName: route.interface,
      destination: address(route.destination),
      defaultRoute: route.isDefaultRoute,
      excluded: route.isExcludedRoute === true
    })) };
}

async function readNetwork(handle: connection.NetHandle): Promise<EasyTierNetwork | null> {
  const capabilities = await connection.getNetCapabilities(handle);
  if (!vpnCapabilities(capabilities)) return null;
  return snapshot(handle, await connection.getConnectionProperties(handle), true);
}

async function readNetworks(): Promise<EasyTierNetwork[]> {
  const handles = await connection.getAllNets();
  if (handles.length > 32) throw new Error('EasyTier network table exceeds limits');
  const matches = await Promise.all(handles.map((handle: connection.NetHandle) => readNetwork(handle)));
  const networks: EasyTierNetwork[] = [];
  for (const network of matches) if (network !== null) networks.push(network);
  return networks;
}

// Show only VPNs with an explicit private route. The operating system reports interface and
// address, so the user must identify the one already established by EasyTier on their device.
export async function easyTierNetworks(): Promise<EasyTierChoice[]> {
  try { return easyTierNetworkChoices(await readNetworks()); }
  catch { return []; }
}

function stopWatch(watch: connection.NetConnection): void {
  try { watch.unregister(() => {}); } catch {}
}

export class EasyTierNetworkGuard implements InkCastBoundRoute {
  private readonly choice: EasyTierChoice;
  private readonly peer: string;
  private watching: connection.NetConnection | null = null;
  private raw: socket.TCPSocket | null = null;
  private handle: connection.NetHandle | null = null;
  private poll: number = -1;
  private checking: boolean = false;
  private ended: boolean = false;
  private onLost: () => void = () => {};

  constructor(choice: EasyTierChoice, peer: string) {
    this.choice = choice;
    this.peer = peer;
  }

  async verified(): Promise<boolean> {
    if (this.ended || this.handle === null) return false;
    try {
      const networks = await readNetworks();
      const network = networks.find((item: EasyTierNetwork) => item.id === this.choice.netId);
      const otherVpnAddresses: string[] = [];
      for (const item of networks) {
        if (item.id !== this.choice.netId) {
          for (const link of item.addresses) otherVpnAddresses.push(link.address);
        }
      }
      return !this.ended && network !== undefined && easyTierRoutePermits(network, this.choice, this.peer, otherVpnAddresses);
    } catch { return false; }
  }

  async open(port: number, lost: () => void): Promise<socket.TLSSocket> {
    this.onLost = lost;
    const handles = await connection.getAllNets();
    this.handle = handles.find((item: connection.NetHandle) => item.netId === this.choice.netId) ?? null;
    if (!await this.verified() || this.handle === null) throw new Error('EasyTier route unavailable');
    await this.listen();
    if (!await this.verified()) throw new Error('EasyTier route unavailable');
    const transport = socket.constructTCPSocketInstance();
    this.raw = transport;
    await transport.bind({ address: this.choice.local.address, port: 0 });
    await this.handle.bindSocket(transport);
    if (!await this.verified()) throw new Error('EasyTier route unavailable');
    await transport.connect({ address: { address: this.peer, port: port }, timeout: 5000 });
    if (!await this.verified()) throw new Error('EasyTier route unavailable');
    const tls = socket.constructTLSSocketInstance(transport);
    this.raw = null;
    return tls;
  }

  private async listen(): Promise<void> {
    if (this.ended) throw new Error('EasyTier route unavailable');
    const watch = connection.createNetConnection({ netCapabilities: { bearerTypes: [connection.NetBearType.BEARER_VPN] } });
    this.watching = watch;
    const id = this.choice.netId;
    watch.on('netAvailable', () => { void this.checkRoute(); });
    watch.on('netLost', (net: connection.NetHandle) => { if (net.netId === id) this.lost(); });
    watch.on('netBlockStatusChange', (info: connection.NetBlockStatusInfo) => {
      if (info.netHandle.netId === id && info.blocked) this.lost();
    });
    watch.on('netCapabilitiesChange', (info: connection.NetCapabilityInfo) => {
      if (info.netHandle.netId === id && !vpnCapabilities(info.netCap)) this.lost();
    });
    watch.on('netConnectionPropertiesChange', (info: connection.NetConnectionPropertyInfo) => {
      try {
        const network = snapshot(info.netHandle, info.connectionProperties, true);
        if (network.id === id && !easyTierRoutePermits(network, this.choice, this.peer)) this.lost();
        else if (network.id !== id && network.addresses.some((link: EasyTierAddress) => link.address === this.peer)) this.lost();
        else void this.checkRoute();
      } catch { this.lost(); }
    });
    await new Promise<void>((resolve, reject) => { watch.register((error) => { if (error) reject(error); else resolve(); }); });
    if (this.ended) {
      stopWatch(watch);
      throw new Error('EasyTier route unavailable');
    }
    this.poll = setInterval(() => { void this.checkRoute(); }, 1500);
  }

  private async checkRoute(): Promise<void> {
    if (this.ended || this.checking) return;
    this.checking = true;
    try { if (!await this.verified() && !this.ended) this.lost(); }
    finally { this.checking = false; }
  }

  private lost(): void {
    if (this.ended) return;
    this.close();
    this.onLost();
  }

  close(): void {
    if (this.ended) return;
    this.ended = true;
    if (this.poll !== -1) clearInterval(this.poll);
    this.poll = -1;
    const watch = this.watching;
    this.watching = null;
    if (watch !== null) stopWatch(watch);
    const raw = this.raw;
    this.raw = null;
    if (raw !== null) void raw.close().catch(() => {});
  }
}
