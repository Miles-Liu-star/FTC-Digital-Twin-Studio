# FTC Digital Twin Studio

**A High-Fidelity Digital Twin and Simulation Platform for FIRST Tech Challenge (FTC) Robots.**

<p align="center">
  <strong>Build. Simulate. Test. Improve.</strong>
</p>

---

## Run the Windows preview

**Phase 1 has passed its hardware-free OpMode milestone.** The Windows runtime executes Team 25787 BioBuzz's original `go` and `ShovelCheck` TeleOps. The WPF dashboard shows live FTC telemetry, motor commands, encoder feedback and servo positions. It supports two virtual gamepads, pause, single-step and recording export.

Double-click **[Studio.cmd](Studio.cmd)** on a configured Windows PC. Choose an input mode under **输入设置**, select an OpMode, click **初始化**, then **启动**. Click **停止** to end the session. Only run trusted projects. TeamCode executes locally with your account's permissions.

**[Three-mode gamepad input](docs/gamepads.md)** supports one keyboard-controlled slot, one controller plus a keyboard, or two exclusively assigned controllers. Use **Ctrl + Shift + F** to switch keyboard slots or **PS / Guide + × / ○** to claim a controller slot. Physical input requires SDL3. Run `Studio.cmd -Mode Build -Fetch` once if it is missing. The [input configuration](config/input.json) is independent of the robot profile.

See [Windows setup, controls, replay and limitations](docs/runtime.md) and [the simulator comparison](docs/references.md). The current bench uses synthetic motor dynamics and a stationary IMU. Field motion, Pinpoint and Pedro autonomous routines remain future work.

---

## Overview

FTC Digital Twin Studio is an independent Windows-based robotics simulation platform designed to reproduce the behavior of real FTC robots in a virtual environment.

The project aims to allow developers to run their existing FTC Java programs without requiring a physical REV Control Hub, Expansion Hub, or competition field.

By combining the official FTC SDK, virtual hardware interfaces, physics simulation, and interactive 3D environments, the platform aims to provide a practical development and testing environment for FTC robotics teams.

The ultimate goal is to create a digital twin that closely represents the physical robot, its hardware, its mechanical systems, and its competition environment.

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

- Import robot CAD models.
- Configure mechanical components and joints.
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

## Target Robot: FTC 25787 BioBuzz

The first reference robot for this project is **FTC Team 25787 BioBuzz**.

The initial simulation environment will be developed around its existing hardware configuration and mechanical architecture.

Planned robot components include:

| Subsystem | Hardware |
|---|---|
| Drivetrain | Four-wheel mecanum drivetrain |
| Shooter | Three independent flywheel motors |
| Intake | Intake motor and transfer mechanism |
| Localization | goBILDA Pinpoint |
| Orientation | REV Control Hub IMU |
| Controller | FTC Gamepad / PS5 Controller |
| Navigation | Pedro Pathing |

Robot dimensions, mass, motor parameters, mechanical properties, and hardware mappings will be configured using actual engineering data rather than assumed values.

The architecture will remain extensible to other FTC robots.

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

The final technology stack will be determined after evaluating existing FTC simulation projects and validating their compatibility with Windows.

Current architectural preferences:

| Component | Preferred Technology |
|---|---|
| FTC Runtime | Java / Android |
| FTC SDK Integration | Official FTC SDK |
| Desktop Development | C# / .NET |
| Desktop Interface | WPF |
| 3D Simulation | Existing FTC simulator or Unity |
| Physics | Physics engine + custom robotics models |
| Communication | Local IPC / TCP |
| Configuration | JSON |
| Data Storage | SQLite |
| Development Environment | VS Code / Android Studio |

Existing open-source FTC simulation implementations will be evaluated and reused where their functionality, licensing, and architecture are suitable.

The project does not intend to unnecessarily recreate existing working solutions.

---

## Development Roadmap

The project will be developed incrementally.

| Phase | Development Goal | Status |
|---|---|---|
| Phase 1 | FTC Runtime Foundation | Verified on two BioBuzz TeleOps |
| Phase 2 | Motor and Hardware Simulation | Basic bench implemented, calibration pending |
| Phase 3 | BioBuzz 3D Robot Model | Planned |
| Phase 4 | Mecanum Drivetrain Physics | Planned |
| Phase 5 | Sensor and Localization Simulation | Planned |
| Phase 6 | FTC Competition Field | Planned |
| Phase 7 | Mechanism and Game Element Physics | Planned |
| Phase 8 | Advanced Testing and Fault Injection | Planned |
| Phase 9 | Complete Windows Desktop Application | Planned |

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
- Verify compatibility with actual BioBuzz TeamCode.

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
- [BIOBUZZ Robot Simulator](https://github.com/N0v4ont0p/BIOBUZZ-Robot-Simulator)
- [Webots](https://cyberbotics.com/)
- [FTC SDK](https://github.com/FIRST-Tech-Challenge/FtcRobotController)

These projects serve as technical references and potential foundations. Their code will only be reused in accordance with their respective licenses.

---

## Project Status

**Current stage · Phase 1 validated on Windows**

The runtime imports an existing TeamCode source tree, compiles the selected OpMode and its dependencies in memory, and uses FTC SDK 12.0.0 with a desktop adapter. The tests cover BioBuzz's two TeleOps and an included iterative Autonomous example. Run `Studio.cmd -Mode Test -Project "C:\path\to\BioBuzz"` to reproduce the checks with the reference project.

The next step is to characterize motor and mechanism dynamics using measured data from the actual robot. Mechanical fidelity and competition performance remain unverified.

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
