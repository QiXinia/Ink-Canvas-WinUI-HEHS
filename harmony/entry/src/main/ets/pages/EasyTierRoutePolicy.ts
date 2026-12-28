export interface EasyTierAddress {
  address: string;
  prefix: number;
}

export interface EasyTierNetworkRoute {
  interfaceName: string;
  destination: EasyTierAddress;
  defaultRoute: boolean;
  excluded: boolean;
}

export interface EasyTierNetwork {
  id: number;
  interfaceName: string;
  vpn: boolean;
  addresses: EasyTierAddress[];
  routes: EasyTierNetworkRoute[];
}

export interface EasyTierChoice {
  netId: number;
  interfaceName: string;
  local: EasyTierAddress;
}

function ipv4(value: string): number {
  const parts = value.split('.');
  if (parts.length !== 4) return -1;
  let result = 0;
  for (const part of parts) {
    const byte = Number(part);
    if (!Number.isInteger(byte) || byte < 0 || byte > 255 || byte.toString() !== part) return -1;
    result = result * 256 + byte;
  }
  return result;
}

function privatePrefix(address: number): number {
  if (address < 0) return 0;
  const first = address >>> 24;
  const second = (address >>> 16) & 255;
  if (first === 10) return 8;
  if (first === 172 && second >= 16 && second <= 31) return 12;
  if (first === 192 && second === 168) return 16;
  return 0;
}

export function easyTierPeerAddress(address: string): boolean {
  return privatePrefix(ipv4(address)) > 0;
}

function routed(address: number, subnet: number, prefix: number): boolean {
  if (address < 0 || subnet < 0 || !Number.isInteger(prefix) || prefix < 0 || prefix > 32) return false;
  const size = Math.pow(2, 32 - prefix);
  return Math.floor(address / size) === Math.floor(subnet / size);
}

function available(network: EasyTierNetwork): boolean {
  return network.vpn && Number.isInteger(network.id) && network.id > 0 && /^[A-Za-z0-9_.-]{1,24}$/.test(network.interfaceName);
}

export function easyTierNetworkChoices(networks: EasyTierNetwork[]): EasyTierChoice[] {
  const choices: EasyTierChoice[] = [];
  for (const network of networks) {
    if (!available(network)) continue;
    if (!network.routes.some((route: EasyTierNetworkRoute) => {
      const prefix = privatePrefix(ipv4(route.destination.address));
      return !route.defaultRoute && !route.excluded && route.interfaceName === network.interfaceName &&
        prefix > 0 && route.destination.prefix >= prefix && route.destination.prefix <= 32;
    })) continue;
    for (const local of network.addresses) {
      if (!easyTierPeerAddress(local.address) || !Number.isInteger(local.prefix) || local.prefix < 8 || local.prefix > 32) continue;
      if (choices.some((choice: EasyTierChoice) => choice.netId === network.id && choice.local.address === local.address &&
        choice.local.prefix === local.prefix)) continue;
      choices.push({ netId: network.id, interfaceName: network.interfaceName, local: { address: local.address, prefix: local.prefix } });
    }
  }
  return choices;
}

export function easyTierRoutePermits(network: EasyTierNetwork, choice: EasyTierChoice, peer: string,
  otherVpnAddresses: string[] = []): boolean {
  if (!available(network) || choice.netId !== network.id || choice.interfaceName !== network.interfaceName || peer === choice.local.address ||
    !Number.isInteger(choice.local.prefix) || choice.local.prefix < 8 || choice.local.prefix > 32 || otherVpnAddresses.includes(peer) ||
    network.addresses.some((address: EasyTierAddress) => address.address === peer) ||
    !network.addresses.some((address: EasyTierAddress) => address.address === choice.local.address && address.prefix === choice.local.prefix)) {
    return false;
  }
  const remote = ipv4(peer);
  if (privatePrefix(remote) === 0 || !easyTierPeerAddress(choice.local.address)) return false;
  let directedPrefix = -1;
  let forbiddenPrefix = -1;
  for (const route of network.routes) {
    const subnet = ipv4(route.destination.address);
    const prefix = route.destination.prefix;
    if (!Number.isInteger(prefix) || prefix < 0 || prefix > 128 || (subnet >= 0 && prefix > 32)) return false;
    if (!routed(remote, subnet, prefix)) continue;
    if (route.excluded || route.interfaceName !== network.interfaceName) {
      forbiddenPrefix = Math.max(forbiddenPrefix, prefix);
    } else if (!route.defaultRoute && privatePrefix(subnet) > 0 && prefix >= privatePrefix(subnet)) {
      directedPrefix = Math.max(directedPrefix, prefix);
    }
  }
  return directedPrefix >= 0 && directedPrefix > forbiddenPrefix;
}
