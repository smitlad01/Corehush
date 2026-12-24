# Contributing to CoreHush

Thank you for your interest in contributing to CoreHush! We welcome contributions to make Windows cleaner, faster, and more energy-efficient for everyone.

---

## Code of Conduct

We are committed to providing a welcoming and harassment-free environment for all contributors. Please be respectful and constructive in all discussions.

---

## Development Setup

1. **Clone the repository**:
   ```cmd
   git clone https://github.com/smitlad01/corehush.git
   cd CoreHush
   ```

2. **Compile the native WPF app & tests**:
   ```powershell
   powershell -ExecutionPolicy Bypass -File native\build_native.ps1
   ```

3. **Compile the background C# daemon**:
   ```cmd
   csc /target:winexe /optimize+ /r:System.Web.Extensions.dll /out:AutoEfficiencyWatcher.exe AutoEfficiencyWatcher.cs
   ```

4. **Run the native test suite**:
   ```cmd
   .\native\CoreHush.Tests.exe
   ```

---

## Testing Guidelines

CoreHush maintains an automated End-to-End test suite across four tiers:
- **Tier 1**: Feature specification contracts (R1–R7)
- **Tier 2**: Boundary conditions and error defense
- **Tier 3**: Pairwise cross-feature interactions
- **Tier 4**: Real-world operational workflows

Before submitting a Pull Request, ensure all 82 tests pass:
```cmd
node tests/run_all_e2e.js
```

---

## Pull Request Process

1. Create a feature branch (`git checkout -b feature/my-feature`).
2. Implement your changes following standard Win32 security and userland safety guidelines.
3. Add unit or E2E tests for new features.
4. Verify tests and linting.
5. Submit your Pull Request targeting the `main` branch with a clear description of the problem solved.
