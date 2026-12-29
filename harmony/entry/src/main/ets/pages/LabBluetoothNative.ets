import { abilityAccessCtrl, common, Permissions } from '@kit.AbilityKit';
import { access, ble, connection, constant } from '@kit.ConnectivityKit';
import { LAB_BLUETOOTH_SERVICE, LabBluetoothMetric, labBluetoothCharacteristic } from './LabBluetoothSample';
import type { LabBluetoothLink } from './LabBluetoothSession';

export const LAB_BLUETOOTH_PERMISSION: Permissions = 'ohos.permission.ACCESS_BLUETOOTH';

export interface LabPairedSensor {
  address: string;
  label: string;
}

export function labBluetoothAvailable(): boolean {
  if (!canIUse('SystemCapability.Communication.Bluetooth.Core')) return false;
  // Adapter state is readable on the supported API levels before ACCESS_BLUETOOTH is granted.
  try { return access.getState() === access.BluetoothState.STATE_ON; }
  catch { return false; }
}

export function labBluetoothGranted(context: common.UIAbilityContext): boolean {
  try {
    return abilityAccessCtrl.createAtManager().checkAccessTokenSync(context.applicationInfo.accessTokenId,
      LAB_BLUETOOTH_PERMISSION) === abilityAccessCtrl.GrantStatus.PERMISSION_GRANTED;
  } catch { return false; }
}

function paired(address: string): boolean {
  return /^([0-9a-f]{2}:){5}[0-9a-f]{2}$/i.test(address) &&
    connection.getPairState(address) === connection.BondState.BOND_STATE_BONDED;
}

function supportsLe(address: string): boolean {
  const transport = connection.getRemoteDeviceTransport(address);
  return transport === connection.BluetoothTransport.TRANSPORT_LE || transport === connection.BluetoothTransport.TRANSPORT_DUAL;
}

export function labPairedSensors(context: common.UIAbilityContext): LabPairedSensor[] {
  if (!labBluetoothAvailable() || !labBluetoothGranted(context)) return [];
  const devices: LabPairedSensor[] = [];
  const seen = new Set<string>();
  for (const address of connection.getPairedDevices()) {
    try {
      if (seen.has(address.toLowerCase()) || !paired(address) || !supportsLe(address)) continue;
      seen.add(address.toLowerCase());
      let label = '';
      try { label = connection.getRemoteDeviceName(address); } catch {}
      label = Array.from(label.replace(/[\u0000-\u001f\u007f-\u009f\u202a-\u202e\u2066-\u2069]/g, '').trim())
        .slice(0, 60).join('');
      devices.push({ address, label });
    } catch { /* A device can be removed in Settings while the chooser is opening. */ }
  }
  return devices;
}

function matchesUuid(actual: string, expected: string): boolean {
  const value = actual.toLowerCase();
  return value === expected || value === expected.slice(4, 8);
}

export class LabNativeBluetoothLink implements LabBluetoothLink {
  private readonly address: string;
  private readonly context: common.UIAbilityContext;
  private client: ble.GattClientDevice | null = null;
  private characteristic: ble.BLECharacteristic | null = null;
  private characteristicUuid: string = '';
  private ready: (() => void) | null = null;
  private disconnected: (() => void) | null = null;

  constructor(address: string, context: common.UIAbilityContext) {
    this.address = address;
    this.context = context;
  }

  allowed(): boolean {
    try { return labBluetoothAvailable() && labBluetoothGranted(this.context) && paired(this.address); }
    catch { return false; }
  }

  private readonly onConnection = (state: ble.BLEConnectionChangeState): void => {
    if (this.client === null || typeof state.deviceId !== 'string' || state.deviceId.toLowerCase() !== this.address.toLowerCase()) return;
    if (state.state === constant.ProfileConnectionState.STATE_CONNECTED) this.ready?.();
    if (state.state === constant.ProfileConnectionState.STATE_DISCONNECTED ||
      state.state === constant.ProfileConnectionState.STATE_DISCONNECTING) this.disconnected?.();
  };

  private readonly onAdapter = (state: access.BluetoothState): void => {
    if (state !== access.BluetoothState.STATE_ON) this.disconnected?.();
  };

  private readonly onBond = (state: connection.BondStateParam): void => {
    if (typeof state.deviceId === 'string' && state.deviceId.toLowerCase() === this.address.toLowerCase() &&
      state.state !== connection.BondState.BOND_STATE_BONDED) {
      this.disconnected?.();
    }
  };

  connect(ready: () => void, disconnected: () => void): void {
    if (this.client !== null || !this.allowed() || !supportsLe(this.address)) throw new Error('Paired device unavailable');
    // The SDK's one-argument GATT client uses LE with automatic connection disabled.
    const client = ble.createGattClientDevice(this.address);
    this.client = client;
    this.ready = ready;
    this.disconnected = disconnected;
    client.on('BLEConnectionStateChange', this.onConnection);
    access.on('stateChange', this.onAdapter);
    connection.on('bondStateChange', this.onBond);
    if (this.allowed()) client.connect();
    else this.disconnected?.();
  }

  async prepare(metric: LabBluetoothMetric): Promise<boolean> {
    const client = this.client;
    if (client === null || !this.allowed()) return false;
    const services = await client.getServices();
    if (this.client !== client || !this.allowed()) return false;
    const uuid = labBluetoothCharacteristic(metric);
    const matches: ble.BLECharacteristic[] = [];
    for (const service of services) {
      if (!matchesUuid(service.serviceUuid, LAB_BLUETOOTH_SERVICE)) continue;
      for (const item of service.characteristics) {
        if (item.properties?.read === false || !matchesUuid(item.serviceUuid, LAB_BLUETOOTH_SERVICE) ||
          !matchesUuid(item.characteristicUuid, uuid)) continue;
        if (matches.length !== 0) return false;
        matches.push(item);
      }
    }
    if (matches.length !== 1) return false;
    this.characteristic = matches[0];
    this.characteristicUuid = uuid;
    return true;
  }

  async read(): Promise<ArrayBuffer | null> {
    const client = this.client;
    const request = this.characteristic;
    if (client === null || request === null || !this.allowed()) return null;
    const result = await client.readCharacteristicValue(request);
    return this.client === client && this.allowed() && matchesUuid(result.serviceUuid, LAB_BLUETOOTH_SERVICE) &&
      matchesUuid(result.characteristicUuid, this.characteristicUuid) ? result.characteristicValue : null;
  }

  close(): void {
    const client = this.client;
    this.client = null;
    this.ready = null;
    this.disconnected = null;
    this.characteristic = null;
    this.characteristicUuid = '';
    if (client === null) return;
    try { connection.off('bondStateChange', this.onBond); } catch {}
    try { access.off('stateChange', this.onAdapter); } catch {}
    try { client.off('BLEConnectionStateChange', this.onConnection); } catch {}
    try { client.disconnect(); } catch {}
    try { client.close(); } catch {}
  }
}
