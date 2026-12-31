# FTC Digital Twin Studio

**A High-Fidelity Digital Twin and Simulation Platform for FIRST Tech Challenge (FTC) Robots.**

<p align="center">
  <strong>Build. Simulate. Test. Improve.</strong>
</p>

---

## Install on Windows

**[GitHub Releases](https://github.com/Miles-Liu-star/FTC-Digital-Twin-Studio/releases)** · Windows 10 version 1809 or later or Windows 11 · x64 · .NET Framework 4.8+

1. Open a release and expand **Assets**. Download **`FTC-Digital-Twin-Studio-Setup.exe`**. If the EXE is missing, that release has no installer. The source ZIP is for developers.
2. Run Setup and choose a writable folder or accept the default. Java, the TeamCode compiler, FTC dependencies and SDL3 are included. No separate JDK, Android SDK or Gradle setup is required.
3. Launch **FTC Digital Twin Studio** from the desktop or Start menu. Open a trusted project through **Workspace**.

The v1.6.1 installer is unsigned. Check the download against the release’s SHA-256 file before running it. To upgrade, close Studio and run the newer installer in the same folder. Uninstall through Windows Settings. Profiles and logs stay under `%LOCALAPPDATA%\FTC Digital Twin Studio`. Your projects stay in their original folders.

## Using Studio

**V2 P1 — Virtual Driver Station.** Open **Driver Station** from the toolbar, choose Autonomous with the left arrow or TeleOp with the right arrow, and use **INIT**, **START**, **STOP** and **RESET ROBOT**. Both views share one Java session, the two gamepads and the same telemetry stream. See the [driver controls and reset behavior](docs/runtime.md#virtual-driver-stationv2-p1).

Studio supports iterative OpMode and SDK LinearOpMode. The WPF dashboard shows live FTC telemetry, motor commands, encoder feedback and servo positions. Iterative programs support pause, single-step and recording export.

**For developers only** — Follow the [Windows toolchain guide](docs/runtime.md), run `Studio.cmd -Mode Build -Fetch` and open **FTC Digital Twin Studio.exe** in the project root. Keep the source and toolchain in place. See the [packaging guide](installer/windows/README.md) to build a new installer when shipping changes.

Choose an input mode under **输入设置**, select an OpMode, click **初始化**, then **启动**. Click **停止** to end the session. Only run trusted projects. TeamCode executes locally with your account's permissions.

**[Gamepad input](docs/gamepads.md)** supports keyboard only, one controller with keyboard, or two controllers. Use **Ctrl + Shift + F** to switch keyboard slots or **Start (Menu / Options) + A (×) or B (○)** to claim a controller slot.

See [Windows setup and controls](docs/runtime.md), [the simulator comparison](docs/references.md), [SDK coverage](docs/SDK_COMPATIBILITY.md) and [limitations](docs/UNSUPPORTED_FEATURES.md).

---

**Configure Robot.** Use **Edit** to open a configuration, then select a Hub, device category and port. Use **Activate** to rebuild the Java HardwareMap from the saved file. See the [configuration guide](docs/runtime.md#configure-robot).

## Overview

FTC Digital Twin Studio is an independent Windows-based robotics simulation platform designed to reproduce the behavior of real FTC robots in a virtual environment.

The project aims to allow developers to run their existing FTC Java programs without requiring a physical REV Control Hub, Expansion Hub, or competition field.

By combining the official FTC SDK, virtual hardware interfaces, physics simulation, and interactive 3D environments, the platform aims to provide a practical development and testing environment for FTC robotics teams.

The ultimate goal is to create a digital twin that closely represents the physical robot, its hardware, its mechanical systems, and its competition environment.

# NOW — Current Project Status

**v1.6.1 · Windows preview**

You can run Java TeamCode on Windows, control it from a virtual Driver Station and inspect the feedback your OpMode receives. Open a trusted FTC project through **Workspace**.

### What Works Now

| Area | Available in the preview |
|---|---|
| FTC runtime | Studio discovers annotated OpModes, compiles Java sources in memory and runs iterative `OpMode` and `LinearOpMode` programs using FTC SDK 12.0.0 with a desktop adapter. |
| Driver Station | Choose Autonomous or TeleOp, then use **INIT**, **START**, **STOP** and **RESET ROBOT**. The dashboard and Driver Station share one current OpMode and one Java session. |
| Configure Robot | Configure Hubs, ports and named devices. Save profiles as JSON or exchange supported wiring through FTC XML. **Activate** rebuilds the Java `HardwareMap` from the saved profile. |
| Input | Use a keyboard, a keyboard plus one controller, or two controllers. Monitor both SDK gamepads and switch assignments during a session. |
| Telemetry and debugging | Inspect live SDK telemetry, device state and runtime errors. Pause and single-step iterative programs, then export a JSONL recording for replay and comparison. |

### How Simulation Works

Select a project OpMode, activate a matching robot configuration and inspect its telemetry.

Each simulation step advances the hardware and SDK clock by 20 ms. The built-in robot starts unbound. Use **Robot Models → Default Robot → Edit** to add parts, then define [Mecanum or differential drive](docs/V3_BIOBUZZ.md#显式配置麦克纳姆底盘) under **Drivetrain geometry**. Activate the Hub configuration and select the saved model. In **Robot Models → Hardware Wiring**, click a motor or servo port, click the target model part, and save the wiring. Select a motor link to edit its installation direction and optional encoder ticks per revolution. Save under the existing name to keep your changes across restarts. **Restore default** resets this model to the original seven boxes after confirmation. Planar position and heading follow the configured wheels’ measured shaft travel. Legacy hardware-profile wheel mappings are ignored. That motion feeds the virtual IMU and Pinpoint odometry. Configured sensors can also report touch, color and distance from a simple 2D scene.

The motor model approximates acceleration, braking and coasting. [BIOBUZZ chassis contacts](docs/V3_BIOBUZZ.md) constrain translation and yaw at the perimeter, four flowers and both hive supports. The IMU and Pinpoint follow the constrained motion. Drive encoders can continue turning against a barrier. Wheel traction, contact loads and load transfer are uncalibrated. Braking distances and autonomous path accuracy still need validation on a physical robot.

### Next Priorities

1. **Windows release validation** — Verify the installer on clean Windows 10 and 11 systems, then test the public download and first launch.
2. **Realistic Physics Engine** — Model rigid-body motion, wheel contact, friction, motor loads and collisions, then compare simulated trajectories with measured robot runs.

## Key Features

The following features represent the planned development goals.

### 1. Native FTC Program Compatibility

- Run existing FTC Java TeamCode projects.
- Preserve the original FTC programming architecture.
- Support FTC SDK hardware interfaces.
- Support TeleOp and Autonomous OpModes.
- Support third-party FTC libraries, including Pedro Pathing.
- Provide virtual hardware implementations.

### 2. 3D Robot Simulation

- Open **Current Robot Model → Model Editor** to [import and edit GLB, glTF, STL, OBJ and primitives](docs/V3_BIOBUZZ.md#stage-1-机器人模型). Review automatic fits in **Combined View**, edit individual colliders, save, then select the model. The [collision workflow](docs/V3_BIOBUZZ.md#stage-2-自动生成碰撞体) updates Java physics at the current pose. The built-in robot remains available.
- Organize model parts and configure their local transforms.
- Simulate robot movement and collisions.
- Model motor behavior and mechanical inertia.
- Simulate mecanum drivetrains.
- Reproduce interactions between robot mechanisms and game elements.

### 3. Virtual Hardware

Planned virtual hardware support includes:

| Hardware | Simulation |
|---|---|
| DcMotor | Power and direction control |
| DcMotorEx | Velocity and encoder feedback |
| Servo | Position and movement |
| CRServo | Continuous rotation |
| IMU | Orientation and angular velocity |
| Encoder | Position and velocity |
| Pinpoint | Localization feedback |
| Gamepad | Virtual controller input |

### 4. Real-Time Telemetry

Monitor robot behavior while a program is running:

- Motor power and velocity.
- Encoder positions.
- Robot coordinates.
- Heading and orientation.
- Sensor readings.
- Program execution status.
- Runtime errors.

### 5. Physics and Failure Simulation

The platform aims to simulate physical conditions and configurable faults, including:

- Wheel friction variations.
- Motor performance changes.
- Battery voltage fluctuations.
- Sensor noise and localization drift.
- Mechanical restrictions.
- Collision events.
- Communication delays.

Simulation scenarios will support repeatable testing through configurable parameters and random seeds.

### 6. Autonomous Debugging

- Visualize autonomous trajectories.
- Compare target and actual robot positions.
- Monitor localization errors.
- Inspect motor outputs.
- Record and replay simulation sessions.
- Analyze autonomous execution results.

---

## Workspace and robot configuration

Studio starts without a project or robot configuration. Select a trusted project and activate a matching configuration. The × button closes a project. EN / 简体 switches the interface language and saves the selection.

Open **Driver Station → Configure Robot → New Configuration** to create an empty draft. Add a Control Hub with its built-in IMU, then choose any additional Hubs, types, names and ports. **Save** stores the draft. **Activate** rebuilds the virtual HardwareMap. You can also import a Studio JSON or FTC XML file.

Click **Workspace** in the upper right to select a trusted project. Studio restores your last successful selection. Project selection and hardware activation are independent.

---

## Technical Architecture

The project is designed around several independent modules.

```text
FTC Digital Twin Studio
│
├── Desktop Application
│   ├── Project Manager
│   ├── Robot Configuration
│   ├── Simulation Controller
│   └── Telemetry Dashboard
│
├── FTC Runtime
│   ├── FTC SDK Integration
│   ├── OpMode Manager
│   ├── Virtual Hardware
│   ├── Hardware Registry
│   └── Gamepad Interface
│
├── Simulation Engine
│   ├── Physics Simulation
│   ├── Motor Models
│   ├── Sensor Models
│   ├── Collision Detection
│   └── Mechanism Simulation
│
├── Digital Twin World
│   ├── Robot Models
│   ├── Competition Fields
│   ├── Game Elements
│   └── Environment
│
└── Communication Layer
    ├── Runtime Communication
    ├── Sensor Data
    ├── Motor Commands
    └── Telemetry
```

The architecture prioritizes separation between FTC program execution, virtual hardware, physical simulation, and graphical presentation.

This allows individual modules to evolve without requiring a complete redesign of the platform.

## Technology Stack

| Component | Current implementation |
|---|---|
| Windows desktop | C# and WPF on .NET Framework 4.8 |
| FTC runtime | Local JVM, in-memory Java compilation and FTC SDK 12.0.0 desktop adapter |
| Communication | JSON over the Java process’s standard streams |
| Configuration | JSON profiles and supported FTC XML import and export |
| Windows distribution | PowerShell build, Java runtime linked with `jlink`, Inno Setup 7 |

---

## Development Roadmap

The project will be developed incrementally.

| Phase | Development Goal | Status |
|---|---|---|
| Phase 1 | FTC Runtime Foundation | Iterative and linear lifecycle tests |
| Phase 2 | Motor and Hardware Simulation | Basic bench implemented, calibration pending |
| Phase 3 | 3D Robot Model | Stage 1 CAD editing and Stage 2 height-aware compound collision available |
| Phase 4 | Mecanum Drivetrain Physics | Planned |
| Phase 5 | Sensor and Localization Simulation | Selected sensors, IMU and Pinpoint implemented |
| Phase 6 | FTC Competition Field | Planned |
| Phase 7 | Mechanism and Game Element Physics | Planned |
| Phase 8 | Advanced Testing and Fault Injection | Planned |
| Phase 9 | Windows desktop and installer | Local install, upgrade and removal verified. Clean Windows validation pending. |

### Phase 1 — FTC Runtime Foundation

The first milestone focuses on the most important technical challenge: running existing FTC programs without physical hardware.

Objectives:

- Establish a Windows-compatible virtual FTC runtime.
- Import existing FTC projects without modifying their original files.
- Implement virtual hardware registration.
- Support virtual motor control and encoder feedback.
- Implement virtual gamepad input.
- Forward FTC telemetry to the simulation interface.
- Support OpMode initialization, execution, and termination.
- Verify compatibility with user-supplied TeamCode.

**Phase 1 will be considered complete only after the runtime successfully executes a real FTC OpMode without a physical Control Hub.**

---

## Design Principles

The project follows several core engineering principles:

**1. Preserve Existing FTC Code**

Existing TeamCode should remain independently buildable and deployable to real robots.

**2. Physics-Based Simulation**

Robot behavior should be calculated using physical and mechanical models rather than predefined animations.

**3. Modular Architecture**

The FTC runtime, simulation engine, desktop interface, and hardware models should remain independently maintainable.

**4. Reproducible Testing**

Simulation conditions, configuration parameters, and test results should be recorded to enable repeatable experiments.

**5. Configurable Hardware**

Robot-specific configurations should be separated from the simulation engine.

**6. Honest Compatibility**

SDK compatibility must be demonstrated through actual tests. Unsupported hardware interfaces and simulation limitations must be documented.

---

## Existing Projects and References

The development process will investigate and evaluate existing projects, including:

- [FTCSim](https://github.com/WheatleyFromPortal2/FTCSim)
- [ftcsim](https://pypi.org/project/ftcsim/)
- [Webots](https://cyberbotics.com/)
- [FTC SDK](https://github.com/FIRST-Tech-Challenge/FtcRobotController)

These projects serve as technical references and potential foundations. Their code will only be reused in accordance with their respective licenses.

---

## Developer verification

Studio compiles TeamCode in memory and runs it against FTC SDK 12.0.0 with a desktop adapter. Run `Studio.cmd -Mode Test` to check empty startup, SDK lifecycle, hardware, telemetry and configuration editor. The hardware regressions use isolated test fixtures.

See the [runtime validation report](docs/P2_COMPLETION_AUDIT.md) and [sensor validation report](docs/P1_VALIDATION.md) for test coverage and open hardware checks.

---

## Vision

We believe robotics development should not depend entirely on access to a physical robot or competition field.

FTC Digital Twin Studio aims to make robot development more accessible, repeatable, and efficient by bringing the physical robot into a virtual environment.

**One robot. One digital twin. Unlimited testing possibilities.**

---

<p align="center">
  <strong>FTC Digital Twin Studio</strong><br/>
  <sub>Developed for the FTC robotics community.</sub>
</p>
