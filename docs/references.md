# Phase 1 runtime choices

The first test is to run Team 25787's existing Java OpModes on Windows while leaving the robot project untouched. Studio uses a desktop JDK for TeamCode, local FTC SDK interfaces for virtual devices and a separate WPF process for controls and telemetry.

This review covers the upstream documentation and license files. No third-party simulator was installed or tested as part of the comparison.

## SDK dependency

[FIRST's v12.0 build file](https://raw.githubusercontent.com/FIRST-Tech-Challenge/FtcRobotController/v12.0/build.dependencies.gradle) and the supplied robot's `build.dependencies.gradle` both specify `RobotCore` and `Hardware` 12.0.0. Reuse those artifacts from the local Gradle cache. Keep the Android-dependent lifecycle and device adapters in Studio. The [FIRST license](https://github.com/FIRST-Tech-Challenge/FtcRobotController/blob/master/LICENSE) includes notice and disclaimer requirements for redistribution.

## Simulator comparison

| Project | Relevant design and licensing | Decision for Studio |
| --- | --- | --- |
| [WheatleyFromPortal2/FTCSim](https://github.com/WheatleyFromPortal2/FTCSim) | Compiles a separate FTC project on a desktop JVM, adapts Android classes and serves a browser UI. No simulator license was evident in the reviewed root files or README. | Closest architectural match. Use its device and lifecycle coverage as a comparison checklist. Leave its code out pending clear reuse terms. |
| [ftcsim 0.1.0.post4](https://pypi.org/project/ftcsim/0.1.0.post4/) | A Python server connects a JVM runtime to a web driver station. PyPI lists GPL-3.0-only with separate FTC SDK terms. The setup wizard adds a module and Gradle tasks to the robot project. | Skip the wizard to preserve read-only import. Revisit its mechanism configuration workflow during CAD integration. |
| [Team 19859 BIOBUZZ Robot Simulator](https://github.com/N0v4ont0p/BIOBUZZ-Robot-Simulator) | Its [simulator guide](https://github.com/N0v4ont0p/BIOBUZZ-Robot-Simulator/blob/main/sim/README.md) describes a TeamCode copy, SDK 12.0, Pedro 3.0.1 and seeded faults. Windows setup uses WSL. The [root license](https://github.com/N0v4ont0p/BIOBUZZ-Robot-Simulator/blob/main/LICENSE) names FIRST. Separate terms for the team's simulator code were unclear. | Use the fault scenarios as test ideas. Keep Team 25787's hardware names and measurements independent of Team 19859's practice robot. |
| [Webots](https://cyberbotics.com/) | Windows support, Java controllers, CAD import and ODE physics. The [software license](https://github.com/cyberbotics/webots/blob/master/LICENSE) is Apache 2.0. | Evaluate for the 3D and drivetrain phases. An FTC adapter would need to send motor commands and return encoder and pose observations on each simulation step. |

## What to verify locally

- `teleop/ShovelCheck.java` exercises two gamepads, an initially uncommanded servo and telemetry without explicit `update()` calls.
- `teleop/go.java` exercises the robot's subsystem constructors, drive outputs, encoder feedback and explicit telemetry updates.
- `AutoCreep.java` needs a separate acceptance test. It extends `LinearOpMode` and uses Pedro Pathing. Team 25787 declares `com.pedropathing:revhub:3.0.2`. Successful TeleOp runs alone leave autonomous timing, localization and path following unverified.
