package studio.hardware;

import com.qualcomm.robotcore.hardware.*;
import java.nio.file.Path;
import java.util.*;

/** The SDK map is the canonical lookup path. Keep wiring and lifecycle data alongside it. */
final class Registry extends HardwareMap {
    record Hub(String id, String type) {}
    record Connection(String id, String hub, Integer port) {}
    record Entry(String id, String name, String type, String hub, Integer port, SimDevice implementation) {}
    record Report(String id, String name, String type, String hub, Integer port,
                  String implementation, String status, String reason) {}

    private final Path config;
    private final boolean wired;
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
            if ("ControlHub".equals(hub.type)) controllers++;
            else if (!"ExpansionHub".equals(hub.type))
                throw new IllegalArgumentException(name + ": unknown hub type " + hub.type);
        }
        if (controllers != 1) throw new IllegalArgumentException("Expected exactly one ControlHub");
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
        return type.equals("CRServo") ? "Servo" : type;
    }

    void register(String type, SimDevice device, Connection wiring) {
        String name = validName(device.getDeviceName());
        String id = wiring == null || wiring.id == null ? type + "/" + name : valid(wiring.id);
        String hub = wiring == null ? null : wiring.hub;
        Integer port = wiring == null ? null : wiring.port;
        if (entries.containsKey(name)) throw new IllegalArgumentException("Duplicate hardware name: " + name);
        if (hub != null && !hubs.contains(hub)) throw new IllegalArgumentException(name + ": unknown hub " + hub);
        if (port != null && (port < 0 || hub == null))
            throw new IllegalArgumentException(name + ": port requires a hub and nonnegative index");
        String bank = portBank(type);
        int count = switch (bank) { case "DcMotorEx" -> 4; case "Servo" -> 6; default -> 0; };
        if (count > 0 && wired && port == null)
            throw new IllegalArgumentException(name + ": missing hub or port for " + type);
        if (count > 0 && port != null && port >= count)
            throw new IllegalArgumentException(name + ": " + type + " port must be 0.." + (count - 1));
        for (Entry e : entries.values()) {
            if (id.equals(e.id)) throw new IllegalArgumentException("Duplicate device ID " + id);
            if (port != null && hub.equals(e.hub) && port.equals(e.port) && bank.equals(portBank(e.type)))
                throw new IllegalArgumentException("Duplicate " + bank + " port " + hub + "/" + port
                        + " (" + e.name + " and " + name + ")");
        }
        if (device instanceof VirtualDevice simple) simple.port = port;
        if (device instanceof DcMotor motor) dcMotor.put(name, motor);
        else if (device instanceof Servo s) servo.put(name, s);
        else if (device instanceof CRServo s) crservo.put(name, s);
        else put(name, device);
        entries.put(name, new Entry(id, name, type, hub, port, device));
    }

    boolean unregister(String name) {
        Entry entry = entries.remove(name);
        if (entry == null) return false;
        var device = entry.implementation;
        if (device instanceof DcMotor) dcMotor.remove(name);
        else if (device instanceof Servo) servo.remove(name);
        else if (device instanceof CRServo) crservo.remove(name);
        else remove(name, device);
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
                : "type mismatch; configured " + entry.type + ", check driver class";
        String message = name + " (" + type.getName() + ") " + category
                + ". Registered " + entries.keySet() + ". Config " + config;
        issues.put(name + "/" + type.getName(), new Report(null, name, type.getSimpleName(), null, null,
                null, entry == null ? "NOT_CONFIGURED" : "ERROR", message));
        return message;
    }

    synchronized List<Report> reports() {
        List<Report> reports = new ArrayList<>();
        for (var e : entries.values()) {
            var d = e.implementation;
            reports.add(new Report(e.id, e.name, e.type, e.hub, e.port, d.getClass().getSimpleName(),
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

    Collection<Entry> entries() { return entries.values(); }
}
