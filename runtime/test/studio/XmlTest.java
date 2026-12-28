package studio;

import com.qualcomm.hardware.gobilda.GoBildaPinpointDriver;
import com.qualcomm.hardware.lynx.LynxEmbeddedBNO055IMUNew;
import com.qualcomm.hardware.rev.*;
import com.qualcomm.robotcore.hardware.*;
import com.qualcomm.robotcore.hardware.configuration.*;
import com.qualcomm.robotcore.hardware.configuration.annotations.DeviceProperties;
import org.xmlpull.v1.XmlPullParser;
import javax.xml.stream.*;
import java.lang.reflect.Proxy;
import java.nio.file.*;
import java.util.*;
import static com.qualcomm.robotcore.hardware.configuration.BuiltInConfigurationType.*;

/** Cross-check WPF export using the RobotCore readers and Hardware type annotations.
 * StAX supplies the two-argument attribute lookup normally provided by Android. */
public final class XmlTest {
    static class I2c extends LynxI2cDeviceConfiguration {
        I2c(XmlPullParser parser) { deserializeAttributes(parser); }
    }
    static class Wired extends DeviceConfiguration {
        Wired(XmlPullParser parser) { deserializeAttributes(parser); }
    }

    private static String tag(Class<?> driver) {
        return driver.getAnnotation(DeviceProperties.class).xmlTag();
    }

    public static void main(String[] args) throws Exception {
        var tags = new HashMap<>(Map.of("heading",tag(LynxEmbeddedBNO055IMUNew.class),
                "limit",tag(RevTouchSensor.class), "light",tag(LED.class), "pot",tag(AnalogInput.class),
                "switch",tag(DigitalChannelImpl.class), "out",tag(DigitalChannelImpl.class),
                "tracking",tag(GoBildaPinpointDriver.class), "color",tag(RevColorSensorV3.class),
                "range",LYNX_COLOR_SENSOR.getXmlTag(), "laser",tag(Rev2mDistanceSensor.class)));
        var buses = Map.of("heading",0, "tracking",1, "color",1, "range",1, "laser",2);
        var ports = Map.of("heading",0, "tracking",0, "color",1, "range",2, "laser",0,
                "limit",0, "light",1, "switch",2, "out",3, "pot",0);
        var factory = XMLInputFactory.newFactory();
        factory.setProperty(XMLInputFactory.SUPPORT_DTD,false);
        factory.setProperty(XMLInputFactory.IS_SUPPORTING_EXTERNAL_ENTITIES,false);
        int hubs = 0;
        try (var in = Files.newInputStream(Path.of(args[0]))) {
            var xml = factory.createXMLStreamReader(in);
            var parser = (XmlPullParser) Proxy.newProxyInstance(XmlTest.class.getClassLoader(),
                    new Class<?>[]{XmlPullParser.class}, (proxy, method, values) -> {
                        if (!method.getName().equals("getAttributeValue")) throw new UnsupportedOperationException(method.toString());
                        return xml.getAttributeValue((String)values[0],(String)values[1]);
                    });
            while (xml.hasNext()) {
                if (xml.next() != XMLStreamConstants.START_ELEMENT) continue;
                String tag = xml.getLocalName();
                if (tag.equals(ROBOT.getXmlTag()) || tag.equals(LYNX_USB_DEVICE.getXmlTag())) continue;
                if (tag.equals(LYNX_MODULE.getXmlTag())) { hubs++; continue; }
                String name = xml.getAttributeValue(null,"name");
                if (!tag.equals(tags.remove(name))) throw new AssertionError("Wrong SDK tag " + tag);
                DeviceConfiguration device = buses.containsKey(name) ? new I2c(parser) : new Wired(parser);
                if (!name.equals(device.getName()) || device.getPort() != ports.get(name) ||
                        device instanceof I2c i2c && i2c.getI2cChannel().channel != buses.get(name))
                    throw new AssertionError("Wrong SDK wiring " + name);
            }
            xml.close();
        }
        if (!tags.isEmpty() || hubs != 2) throw new AssertionError("Missing XML devices " + tags);
        System.out.println("PASS WPF XML read by FTC 12 DeviceConfiguration and LynxI2cDeviceConfiguration, SDK tags and channel assignments");
    }
}
