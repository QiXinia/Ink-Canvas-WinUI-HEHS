package hehs.inkcanvas.qiqi.lab

import android.Manifest
import android.annotation.SuppressLint
import android.bluetooth.BluetoothDevice
import android.bluetooth.BluetoothGatt
import android.bluetooth.BluetoothGattCallback
import android.bluetooth.BluetoothGattCharacteristic
import android.bluetooth.BluetoothManager
import android.bluetooth.BluetoothProfile
import android.content.Context
import android.content.pm.PackageManager
import android.os.Build
import android.os.Handler
import android.os.Looper

internal interface LabBluetoothAccess {
    val supported: Boolean
    val permissionGranted: Boolean
    fun pairedDevices(): List<LabBluetoothDevice>
}

internal class LabBluetoothEnvironment(context: Context) : LabBluetoothAccess {
    private val application = context.applicationContext
    override val supported get() = application.packageManager.hasSystemFeature(PackageManager.FEATURE_BLUETOOTH_LE)
    override val permissionGranted get() = application.checkSelfPermission(
        if (Build.VERSION.SDK_INT >= 31) Manifest.permission.BLUETOOTH_CONNECT else Manifest.permission.BLUETOOTH
    ) == PackageManager.PERMISSION_GRANTED

    @SuppressLint("MissingPermission")
    override fun pairedDevices(): List<LabBluetoothDevice> {
        if (!supported || !permissionGranted) return emptyList()
        return runCatching {
            val adapter = application.getSystemService(BluetoothManager::class.java)?.adapter ?: return emptyList()
            if (!adapter.isEnabled) return emptyList()
            adapter.bondedDevices.orEmpty()
                .filter { it.type == BluetoothDevice.DEVICE_TYPE_LE || it.type == BluetoothDevice.DEVICE_TYPE_DUAL }
                .map { device ->
                    val label = device.name?.filterNot(Char::isISOControl)?.trim()?.take(80)?.ifBlank { null }
                    PairedDevice(application, device, label)
                }
                .sortedBy { it.label.orEmpty().lowercase() }
        }.getOrDefault(emptyList())
    }
}

private class PairedDevice(
    private val context: Context, private val device: BluetoothDevice, override val label: String?,
) : LabBluetoothDevice {
    @SuppressLint("MissingPermission")
    override fun connect(events: LabBluetoothLink.Events): LabBluetoothLink? {
        if (device.bondState != BluetoothDevice.BOND_BONDED) return null
        return EnvironmentalGatt(device, events).takeIf { it.open(context) }
    }
}

@SuppressLint("MissingPermission")
private class EnvironmentalGatt(
    private val device: BluetoothDevice, private val events: LabBluetoothLink.Events,
) : BluetoothGattCallback(), LabBluetoothLink {
    private val main = Handler(Looper.getMainLooper())
    private var connection: BluetoothGatt? = null
    private var characteristic: BluetoothGattCharacteristic? = null

    fun open(context: Context): Boolean {
        connection = device.connectGatt(context, false, this, BluetoothDevice.TRANSPORT_LE)
        return connection != null
    }

    override fun discover(): Boolean = connection?.discoverServices() == true

    override fun select(metric: LabBluetoothMetric): Boolean {
        characteristic = connection?.getService(LAB_ENVIRONMENT_SERVICE)?.getCharacteristic(metric.characteristic)
            ?.takeIf { it.properties and BluetoothGattCharacteristic.PROPERTY_READ != 0 }
        return characteristic != null
    }

    override fun read(): Boolean {
        if (device.bondState != BluetoothDevice.BOND_BONDED) return false
        val field = characteristic ?: return false
        return connection?.readCharacteristic(field) == true
    }

    override fun onConnectionStateChange(gatt: BluetoothGatt, status: Int, newState: Int) = deliver(gatt) {
        when {
            status != BluetoothGatt.GATT_SUCCESS || newState == BluetoothProfile.STATE_DISCONNECTED -> events.disconnected()
            newState == BluetoothProfile.STATE_CONNECTED -> events.connected()
        }
    }

    override fun onServicesDiscovered(gatt: BluetoothGatt, status: Int) = deliver(gatt) {
        if (status == BluetoothGatt.GATT_SUCCESS) events.discovered() else events.disconnected()
    }

    override fun onCharacteristicRead(
        gatt: BluetoothGatt, characteristic: BluetoothGattCharacteristic, value: ByteArray, status: Int,
    ) = captureValue(gatt, characteristic, value, status)

    @Suppress("DEPRECATION", "OVERRIDE_DEPRECATION")
    override fun onCharacteristicRead(gatt: BluetoothGatt, characteristic: BluetoothGattCharacteristic, status: Int) =
        captureValue(gatt, characteristic, characteristic.value ?: ByteArray(0), status)

    private fun captureValue(gatt: BluetoothGatt, field: BluetoothGattCharacteristic, data: ByteArray, status: Int) {
        val value = if (data.size in 2..4) data.copyOf() else ByteArray(0)
        deliver(gatt) {
            if (field.uuid != characteristic?.uuid || field.service?.uuid != LAB_ENVIRONMENT_SERVICE) return@deliver
            if (status == BluetoothGatt.GATT_SUCCESS) events.value(value) else events.disconnected()
        }
    }

    private inline fun deliver(gatt: BluetoothGatt, crossinline dispatch: () -> Unit) {
        main.post { if (connection === gatt) dispatch() }
    }

    override fun close() {
        val gatt = connection
        connection = null
        characteristic = null
        if (gatt != null) {
            runCatching { gatt.disconnect() }
            runCatching { gatt.close() }
        }
    }
}
