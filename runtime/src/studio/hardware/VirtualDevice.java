package studio.hardware;

abstract class VirtualDevice implements SimDevice {
    private final String name;

    VirtualDevice(String name) { this.name = name; }

    Integer port;
    private volatile String lastUnsupported = "";
    private final java.util.Set<String> unsupported = java.util.concurrent.ConcurrentHashMap.newKeySet();
    @Override public int unsupportedCount() { return unsupported.size(); }
    @Override public String status() { return closed ? "REGISTERED" : "READY"; }
    @Override public String reason() { return closed && lastUnsupported.isEmpty() ? "Closed" : lastUnsupported; }

    int portNumber() {
        if (port == null) throw unsupported("physical ports");
        return port;
    }

    @Override public Manufacturer getManufacturer() { return Manufacturer.Other; }
    @Override public String getDeviceName() { return name; }
    @Override public String getConnectionInfo() { return "virtual/" + name; }
    @Override public int getVersion() { return 1; }
    private volatile boolean closed;
    @Override public synchronized void close() { closed = true; }

    final void requireOpen() {
        if (closed) throw new IllegalStateException(getConnectionInfo() + " is closed");
    }

    UnsupportedOperationException unsupported(String operation) {
        unsupported.add(operation);
        lastUnsupported = getConnectionInfo() + " does not simulate " + operation;
        return new UnsupportedOperationException(lastUnsupported);
    }

    static double clip(double value, double min, double max) {
        if (!Double.isFinite(value)) throw new IllegalArgumentException("Non-finite hardware command");
        return Math.max(min, Math.min(max, value));
    }
}
