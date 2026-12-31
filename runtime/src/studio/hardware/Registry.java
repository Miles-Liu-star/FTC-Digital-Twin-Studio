package studio.hardware;

import com.qualcomm.robotcore.hardware.*;
import java.nio.file.Path;
import java.util.*;

/** The SDK map is the canonical lookup path. Keep wiring and lifecycle data alongside it. */
final class Registry extends HardwareMap {
    record Hub(String id, String type, String imuModel, String logo, String usb) {}
    record Connection(String id, String hub, Integer port, Integer bus, Integer address) {}
    record Entry(String id, String name, String type, String hub, Integer port, Integer bus, Integer address,
                 SimDevice implementation, boolean persistentId) {}
    record Report(String id, String name, String type, String hub, Integer port,
                  Integer bus, Integer address, String support, String implementation, String status, String reason) {}

    private final Path config;
    private final boolean wired;
    private String control;
    private final Set<String> hubs = new LinkedHashSet<>();
    private final Map<String, Entry> entries = new LinkedHashMap<>();
    private final Map<String, Report> issues = new LinkedHashMap<>();

    Registry(Path config, List<String> hubs) {
        this(config, hubs, null);
    }

    Registry(Path config, List<String> hubs, Map<String, Hub> hubInfo) {
        super(null, null);
        this.config = config;
        wired = hubInfo != null;
        dcMotor = diagnosticMapping(dcMotor);
        servo = diagnosticMapping(servo);
        crservo = diagnosticMapping(crservo);
        digitalChannel = diagnosticMapping(digitalChannel);
        touchSensor = diagnosticMapping(touchSensor);
        analogInput = diagnosticMapping(analogInput);
        led = diagnosticMapping(led);
        colorSensor = diagnosticMapping(colorSensor);
        opticalDistanceSensor = diagnosticMapping(opticalDistanceSensor);
        lightSensor = diagnosticMapping(lightSensor);
        if (hubs != null) for (String name : hubs) {
            if (!this.hubs.add(validName(name))) throw new IllegalArgumentException("Duplicate hub " + name);
        }
        if (wired) validateHubs(hubInfo);
    }

    private void validateHubs(Map<String, Hub> hubInfo) {
        if (!hubs.equals(hubInfo.keySet()))
            throw new IllegalArgumentException("hubInfo must match the declared hubs");
        Set<String> identifiers = new HashSet<>();
        int controllers = 0;
        for (String name : hubs) {
            Hub hub = hubInfo.get(name);
            if (hub == null || !valid(hub.id).startsWith("virtual-") || hub.id.length() == "virtual-".length())
                throw new IllegalArgumentException(name + ": expected a virtual- hub ID");
            if (!identifiers.add(hub.id)) throw new IllegalArgumentException("Duplicate hub ID " + hub.id);
            if ("ControlHub".equals(hub.type)) { controllers++; control = name; }
            else if (!"ExpansionHub".equals(hub.type))
                throw new IllegalArgumentException(name + ": unknown hub type " + hub.type);
        }
        if (!hubs.isEmpty() && controllers != 1) throw new IllegalArgumentException("Expected exactly one ControlHub");
    }

    private <T extends HardwareDevice> DeviceMapping<T> diagnosticMapping(DeviceMapping<T> original) {
        var mapping = new DeviceMapping<T>(original.getDeviceTypeClass()) {
            @Override public T get(String name) {
                if (!contains(name.trim()))
                    throw new IllegalArgumentException(problem(getDeviceTypeClass(), name, null));
                return super.get(name);
            }
        };
        allDeviceMappings.set(allDeviceMappings.indexOf(original), mapping);
        return mapping;
    }

    private static String valid(String value) {
        if (value == null || value.isBlank() || !value.equals(value.strip()))
            throw new IllegalArgumentException("Invalid name or ID [" + value + "]");
        return value;
    }

    private String validName(String value) {
        valid(value);
        // The WPF JSON reader reserves __type in dictionaries keyed by device and Hub names.
        if (wired && (value.equals("__type") || Character.isSpaceChar(value.charAt(0)) || Character.isSpaceChar(value.charAt(value.length() - 1))
                || value.chars().anyMatch(c -> Character.isISOControl(c) || "/\\:*?\"<>|".indexOf(c) >= 0)))
            throw new IllegalArgumentException("Invalid hardware or hub name [" + value + "]");
        return value;
    }

    private static String portBank(String type) {
        // Both kinds of servo use the same PWM connectors on each Hub.
        if (SensorSpec.ADDRESSES.containsKey(type)) return "I2C";
        return switch (type) {
            case "CRServo" -> "Servo";
            case "DigitalChannel", "TouchSensor", "LED" -> "Digital";
            default -> type;
        };
    }

    void register(String type, SimDevice device, Connection wiring) {
        String name = validName(device.getDeviceName());
        if (wired && hubs.isEmpty()) throw new IllegalArgumentException(name + ": device requires a Hub");
        String id = wiring == null || wiring.id == null ? type + "/" + name : valid(wiring.id);
        String hub = wiring == null ? null : wiring.hub;
        Integer port = wiring == null ? null : wiring.port;
        if (entries.containsKey(name) || wired && hubs.contains(name)) throw new IllegalArgumentException("Duplicate hardware name: " + name);
        if (hub != null && !hubs.contains(hub)) throw new IllegalArgumentException(name + ": unknown hub " + hub);
        if (port != null && (port < 0 || hub == null))
            throw new IllegalArgumentException(name + ": port requires a hub and nonnegative index");
        String bank = portBank(type);
        boolean i2c = bank.equals("I2C");
        Integer bus = wiring == null ? null : wiring.bus;
        Integer address = wiring == null ? null : wiring.address;
        int count = switch (bank) {
            case "DcMotorEx", "AnalogInput", "I2C" -> 4;
            case "Servo" -> 6;
            case "Digital" -> 8;
            default -> 0;
        };
        if (i2c && (wired || port != null || bus != null || address != null)) {
            if (port == null || !port.equals(bus) || !SensorSpec.ADDRESSES.get(type).equals(address))
                throw new IllegalArgumentException(name + ": invalid I2C port, bus or fixed 7-bit address");
            if (device instanceof VirtualImu imu && !hub.equals(control) && !"BNO055".equals(imu.model()))
                throw new IllegalArgumentException(name + ": only BNO055 supported for legacy Expansion Hub IMU");
            if (type.equals("IMU") ? port != 0 : port == 0 && hub.equals(control))
                throw new IllegalArgumentException(name + ": Control Hub port 0 reserved for built-in IMU");
        } else if (!i2c && (bus != null || address != null))
            throw new IllegalArgumentException(name + ": unexpected I2C wiring");
        if (count > 0 && wired && port == null)
            throw new IllegalArgumentException(name + ": missing hub or port for " + type);
        if (count > 0 && port != null && port >= count)
            throw new IllegalArgumentException(name + ": " + type + " port must be 0.." + (count - 1));
        for (Entry e : entries.values()) {
            if (id.equals(e.id)) throw new IllegalArgumentException("Duplicate device ID " + id);
            if (i2c && bus != null && hub.equals(e.hub) && bus.equals(e.bus) && address.equals(e.address))
                throw new IllegalArgumentException("Duplicate I2C address on " + hub + "/" + bus + " (" + e.name + " and " + name + ")");
            if (!i2c && port != null && hub.equals(e.hub) && port.equals(e.port) && bank.equals(portBank(e.type)))
                throw new IllegalArgumentException("Duplicate " + bank + " port " + hub + "/" + port
                        + " (" + e.name + " and " + name + ")");
        }
        if (device instanceof VirtualDevice simple) simple.port = port;
        if (i2c && bus != null) {
            String link = "virtual/" + hub + "/I2C " + bus + "/0x" + Integer.toHexString(address);
            if (device instanceof VirtualImu imu) imu.connection = link;
            if (device instanceof VirtualPinpoint pinpoint) pinpoint.connection = link;
        }
        if (device instanceof DcMotor motor) dcMotor.put(name, motor);
        else if (device instanceof Servo s) servo.put(name, s);
        else if (device instanceof CRServo s) crservo.put(name, s);
        else if (device instanceof DigitalChannel c) digitalChannel.put(name, c);
        else if (device instanceof TouchSensor t) touchSensor.put(name, t);
        else if (device instanceof LED l) led.put(name, l);
        else if (device instanceof AnalogInput a) analogInput.put(name, a);
        else if (device instanceof ColorRangeSensor c) {
            colorSensor.put(name, c);
            opticalDistanceSensor.putLocal(name, c);
            lightSensor.putLocal(name, c);
        } else if (device instanceof ColorSensor c) colorSensor.put(name,c);
        else if (!(device instanceof ConfigOnly)) put(name, device);
        entries.put(name, new Entry(id, name, type, hub, port, bus, address, device, wiring != null && wiring.id != null));
    }

    boolean unregister(String name) {
        Entry entry = entries.get(name);
        if (wired && entry != null && entry.implementation instanceof VirtualImu)
            throw new IllegalArgumentException(name + ": cannot remove built-in IMU");
        entries.remove(name);
        if (entry == null) return false;
        var device = entry.implementation;
        if (device instanceof DcMotor) dcMotor.remove(name);
        else if (device instanceof Servo) servo.remove(name);
        else if (device instanceof CRServo) crservo.remove(name);
        else if (device instanceof DigitalChannel) digitalChannel.remove(name);
        else if (device instanceof TouchSensor) touchSensor.remove(name);
        else if (device instanceof LED) led.remove(name);
        else if (device instanceof AnalogInput) analogInput.remove(name);
        else if (device instanceof ColorRangeSensor) {
            colorSensor.remove(name);
            opticalDistanceSensor.remove(name);
            lightSensor.remove(name);
        } else if (device instanceof ColorSensor) colorSensor.remove(name);
        else if (!(device instanceof ConfigOnly)) remove(name, device);
        device.close();
        return true;
    }

    @Override public HardwareDevice get(String name) { return get(HardwareDevice.class, name); }

    @Override public <T> T get(Class<? extends T> type, String name) {
        return lookup(type, name, true);
    }

    @Override public <T> T tryGet(Class<? extends T> type, String name) {
        return lookup(type, name, false);
    }

    private <T> T lookup(Class<? extends T> type, String name, boolean required) {
        T value;
        try {
            value = super.tryGet(type, name);
        } catch (RuntimeException | LinkageError error) {
            throw new IllegalStateException(problem(type, name, error), error);
        }
        if (value == null) {
            String message = problem(type, name, null);
            if (required) throw new IllegalArgumentException(message);
        }
        return value;
    }

    private synchronized String problem(Class<?> type, String name, Throwable error) {
        Entry entry = entries.get(name.trim());
        String category = error != null ? "driver initialization failed: " + error
                : entry == null ? "not configured; check spelling and active profile"
                : entry.implementation instanceof ConfigOnly ? "configuration only; no simulation driver"
                : "type mismatch; configured " + entry.type + ", check driver class";
        String message = name + " (" + type.getName() + ") " + category
                + ". Registered " + entries.keySet() + ". Config " + config;
        issues.put(name + "/" + type.getName(), new Report(null, name, type.getSimpleName(), null, null,
                null, null, "Not Supported", null, entry == null ? "NOT_CONFIGURED" : "ERROR", message));
        return message;
    }

    synchronized List<Report> reports() {
        List<Report> reports = new ArrayList<>();
        for (var e : entries.values()) {
            var d = e.implementation;
            String support = d instanceof ConfigOnly ? "Configuration Only" :
                    d instanceof DigitalChannel || d instanceof LED || d instanceof AnalogInput ? "Fully Simulated" :
                    "Basic Simulation";
            reports.add(new Report(e.id, e.name, e.type, e.hub, e.port, e.bus, e.address, support, d.getClass().getSimpleName(),
                    d.status(), d.reason()));
        }
        reports.addAll(issues.values());
        return reports;
    }

    Map<String, HardwareDevice> devices() {
        var result = new LinkedHashMap<String, HardwareDevice>();
        entries.forEach((name, entry) -> result.put(name, entry.implementation));
        return Collections.unmodifiableMap(result);
    }

    static final class ConfigOnly extends VirtualDevice {
        ConfigOnly(String name) { super(name); }
        @Override public void resetDeviceConfigurationForOpMode() {}
        @Override public String status() { return "CONFIG_ONLY"; }
        @Override public String reason() { return "No simulation driver, omitted from HardwareMap"; }
        @Override public Map<String,Object> snapshot() { return Map.of("type", "configurationOnly"); }
    }

    Collection<Entry> entries() { return entries.values(); }
}
