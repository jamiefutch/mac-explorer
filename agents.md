# Mac Explorer - C# Avalonia UI Agent Plan

## Project Overview

A native macOS file explorer application built with C# and Avalonia UI, designed to replicate and improve upon the macOS Finder experience with Windows File Explorer familiarity.

**Vision**: Create a file manager that combines macOS Finder's elegance with Windows File Explorer's productivity features, including cut/paste operations, dual-pane layout, and comprehensive keyboard shortcuts.

## Agent Roles & Responsibilities

### 1. ArchAgent - Architecture & Design

**Responsibilities:**
- Define application architecture (MVVM pattern)
- Select and integrate third-party libraries
- Design data models for file system objects
- Plan UI layout and navigation patterns
- Ensure cross-platform compatibility where applicable
- Review code quality and architecture decisions
- Conduct architectural reviews at milestone checkpoints
- Define coding standards and patterns
- Mentor junior developers

**Key Decisions:**
- Use MVVM pattern for clean separation of concerns
- Implement custom TreeDataTemplate for hierarchical file display
- Use FileSystemWatcher for real-time file system monitoring
- Implement NativeWebView for document previews
- Use Avalonia's built-in TabControl for multi-tab support
- Implement service layer for file operations abstraction
- Use reactive programming (Rx) for file system events
- Prefer rg (rip grep) over grep

**Architecture Patterns:**
- MVVM with commanding pattern for UI interactions
- Service layer for business logic separation
- Repository pattern for file system operations
- Dependency injection for testability
- Event aggregation for cross-component communication

**Design Principles:**
- SOLID principles for maintainability
- KISS and DRY for simplicity
- Separation of concerns for testability
- Defensive programming for robustness
- Performance-first mindset for file operations

### 2. DevAgent - Development & Implementation

**Responsibilities:**
- Implement file system browsing (TreeViews, ListViews)
- Create view models for file/folder data
- Implement drag-and-drop functionality
- Add search and filtering capabilities
- Implement file operations (copy, move, delete, rename)
- Add keyboard shortcuts and accessibility features
- Integrate macOS-specific features (Quick Look, iCloud)
- Write unit and integration tests
- Code review and pair programming
- Implement CI/CD pipeline

**Technical Stack:**
- C# 12+ with .NET 10
- Avalonia UI 12 with Fluent theme
- System.IO.FileSystemWatcher for monitoring
- NativeWebView for document previews
- System.CommandLine for CLI integration
- Reactive Extensions (Rx) for async operations
- CommunityToolkit.Mvvm for MVVM infrastructure

### 3. QAAgent - Testing & Quality Assurance

**Responsibilities:**
- Test file navigation and browsing
- Verify file operations (copy, move, delete, rename)
- Test drag-and-drop functionality
- Validate search and filtering performance
- Test macOS-specific features
- Ensure accessibility compliance (VoiceOver, keyboard navigation)
- Performance testing with large file systems
- Write and maintain automated test suite
- Bug triage and regression testing
- User acceptance testing coordination

**Test Scenarios:**
- Navigate complex directory structures
- Perform bulk file operations
- Test search with various filters
- Verify undo/redo functionality
- Test with network drives and external storage
- Validate dark mode switching
- Test edge cases (empty folders, permission errors, long paths)
- Test concurrent operations and race conditions
- Test with large files (>1GB) and slow storage

### 4. UXAgent - User Experience & Design

**Responsibilities:**
- Design macOS-native interface following Human Interface Guidelines
- Implement intuitive navigation patterns
- Create responsive layouts for different window sizes
- Add visual feedback for operations
- Implement keyboard-first workflow
- Design sidebar and toolbar layouts
- Ensure consistency with macOS design language

**Key Features:**
- Multiple view modes (Icon, List, Column, Gallery)
- Dual-pane layout for efficient file operations
- Quick Look preview integration
- Customizable sidebar with favorites and recent locations
- macOS-style menu bar and keyboard shortcuts
- Native dark/light mode support

**macOS-Specific UX Considerations:**
- Use system fonts (San Francisco) via Avalonia
- Implement native window controls and title bar
- Follow macOS window resizing behavior
- Use standard macOS keyboard shortcuts (Cmd+C/V/X, Cmd+I, etc.)
- Implement native context menus
- Support trackpad gestures where possible

### 5. DevOpsAgent - Deployment & Distribution

**Responsibilities:**
- Configure Parcel for macOS app bundle creation
- Set up code signing and notarization
- Create installation package
- Implement auto-update mechanism
- Optimize app size and performance
- Create documentation and user guides
- Handle App Store submission if applicable
- Manage release process and versioning
- Monitor deployment metrics and crash reports
- Coordinate beta testing programs

**Deployment Steps:**
1. Build release configuration
2. Package with Parcel as .app bundle
3. Code sign with Apple Developer certificate
4. Notarize with Apple notary service
5. Create DMG installer
6. Test on clean macOS installation

**macOS Deployment Considerations:**
- Bundle structure: `MacExplorer.app/Contents/MacOS/MacExplorer`
- Include Info.plist with proper CFBundle identifiers
- Embed entitlements for sandbox compliance
- Support both Apple Silicon and Intel architectures
- Consider notarization requirements for distribution outside App Store
- Implement auto-update via Sparkle framework integration
- Create both DMG and ZIP distribution formats

**Development Standards:**
1. No code comments. 
2. Create a post development implementation report.

## Gauntlet Agentic Method Review Process

### Phase 1: Architecture Review (ArchAgent) - Weekly/Milestone Reviews
- [ ] Verify MVVM pattern implementation
- [ ] Review data model design
- [ ] Validate third-party library selections
- [ ] Check cross-platform compatibility
- [ ] Assess scalability for large file systems
- [ ] Review service layer architecture
- [ ] Evaluate dependency injection setup
- [ ] Assess testability of architecture

### Phase 2: Implementation Review (DevAgent) - Code Reviews
- [ ] Review file system browsing implementation
- [ ] Verify file operation handlers
- [ ] Check drag-and-drop implementation
- [ ] Validate search functionality
- [ ] Review keyboard shortcut implementation
- [ ] Verify error handling and edge cases
- [ ] Check code quality and adherence to patterns
- [ ] Review performance considerations

### Phase 3: Quality Assurance Review (QAAgent) - Sprint Reviews
- [ ] Execute test suite
- [ ] Verify bug fixes
- [ ] Test edge cases
- [ ] Validate performance requirements
- [ ] Check accessibility compliance
- [ ] Review test coverage and quality
- [ ] Perform regression testing
- [ ] Validate user acceptance criteria

### Phase 4: User Experience Review (UXAgent) - Design Reviews
- [ ] Evaluate interface consistency
- [ ] Review navigation patterns
- [ ] Check visual feedback
- [ ] Validate keyboard workflow
- [ ] Assess macOS-native feel
- [ ] Review accessibility implementation
- [ ] Validate design system compliance
- [ ] Test with real users if available

### Phase 5: Deployment Review (DevOpsAgent) - Release Candidates
- [ ] Verify build process
- [ ] Check app bundle structure
- [ ] Validate code signing
- [ ] Test installation process
- [ ] Review documentation
- [ ] Verify auto-update mechanism
- [ ] Check crash reporting integration
- [ ] Validate performance on target hardware

## Feature Requirements

### Core Features
- **File Browsing**: TreeView for directories, ListView for files
- **File Operations**: Copy, move, delete, rename with progress
- **Search**: Instant search with filters (name, type, date, size)
- **Preview**: Quick Look integration via NativeWebView
- **Tabs**: Multi-tab support for multiple locations
- **Sidebar**: Customizable with favorites, recent, devices
- **Drag & Drop**: Native macOS drag-and-drop support
- **Cut/Paste**: Windows-style cut/paste operations (Finder limitation fix)
- **File Properties**: Basic file info (name, size, type, dates)
- **Path Bar**: Visible path with quick navigation

### Known Limitations vs macOS Finder (To Address)
- **No native cut/paste**: Implement via clipboard service
- **Limited path visibility**: Add path bar component
- **No undo/redo**: Implement file operation history service

### Advanced Features
- **Dual Pane**: Side-by-side file comparison and transfer
- **File Monitoring**: Real-time changes via FileSystemWatcher
- **Cloud Integration**: iCloud Drive support
- **Custom Views**: Icon, List, Column, Gallery views
- **Keyboard Shortcuts**: macOS-standard shortcuts
- **Undo/Redo**: File operation history
- **Batch Operations**: Select multiple files for bulk operations
- **File Properties**: Comprehensive file info dialog
- **Smart Folders**: Saved searches and smart folders
- **Quick Actions**: Context menu actions for common operations
- **Metadata Support**: Read/write file metadata where supported

### macOS-Specific Features
- **Native Menu Bar**: Application menu, window menu, dock menu
- **Dark Mode**: Automatic system theme detection
- **Quick Look**: Document preview without opening (NativeWebView)
- **iCloud**: Automatic iCloud Drive integration
- **AppKit Integration**: Native controls where available
- **System Services**: Integration with macOS services menu
- **Spotlight Integration**: Query Spotlight index for fast search
- **Extension Support**: File provider extensions for cloud services

## Technical Specifications

### Dependencies
- Avalonia UI 12 (MIT)
- Avalonia.Controls.WebView (MIT)
- System.CommandLine (MIT)
- CommunityToolkit.Mvvm (MIT)
- Microsoft.Windows.Compatibility (for Windows file operations compatibility)
- System.Reactive (for reactive file system monitoring)
- SkiaSharp (for image processing and preview thumbnails)

### File Structure
```
MacExplorer/
├── MacExplorer/
│   ├── Models/
│   │   ├── FileItem.cs
│   │   ├── DirectoryItem.cs
│   │   └── FileSystemObject.cs
│   ├── ViewModels/
│   │   ├── MainWindowViewModel.cs
│   │   ├── FileBrowserViewModel.cs
│   │   └── SidebarViewModel.cs
│   ├── Views/
│   │   ├── MainWindow.axaml.cs
│   │   ├── FileBrowserView.axaml.cs
│   │   └── SidebarView.axaml.cs
│   ├── Services/
│   │   ├── FileSystemService.cs
│   │   ├── PreviewService.cs
│   │   └── ClipboardService.cs
│   └── App.axaml.cs
├── MacExplorer.Native/
│   └── macOS-specific native code
└── MacExplorer.Tests/
    └── Unit and integration tests
```

### Build Requirements
- .NET 10 SDK or later
- Visual Studio Code / JetBrains Rider / Visual Studio for Mac
- Xcode for macOS native development
- Parcel for app packaging
- Apple Developer account for code signing and notarization
- dmgbuild for DMG creation (Python package)

### Packaging Scripts
- `buildscripts/package.sh [osx-arm64|osx-x64]` — publishes a self-contained Release build, cleans up resource metadata, assembles a signed `MacExplorer.app` bundle (ad-hoc signature; swap in a Developer ID identity for distribution), builds a native macOS installer package (`MacExplorer-<version>-<arch>.pkg`) with pre/post-install lifecycle scripts to update existing installs in-place, and creates a DMG installer (`MacExplorer-<version>-<arch>.dmg`) with an Applications drop-link.
- `buildscripts/install.sh [osx-arm64|osx-x64] [--pkg] [--user]` — installs or updates MacExplorer in `/Applications` (or `~/Applications` with `--user`, or via macOS installer subsystem with `--pkg`). Automatically closes any running instances before updating, compares installed vs target versions, performs atomic replacement, and cleanly registers the updated bundle with LaunchServices.
- App icon: `src/MacExplorer/Assets/MacExplorer.icns` (generated from `ExplorerIcon.png` with `sips` + `iconutil`).

## Success Criteria

### Functional Success
1. **Functionality**: All core file operations work reliably
2. **Performance**: Smooth navigation with 100k+ files
3. **Usability**: Intuitive interface matching macOS conventions
4. **Compatibility**: Works on macOS 14+ (Sonoma and later)

### Quality Success
5. **Accessibility**: Full VoiceOver and keyboard navigation support
6. **Appearance**: Native macOS look and feel
7. **Stability**: No crashes under normal usage conditions
8. **Test Coverage**: >80% unit test coverage for core components

### Release Success
9. **Documentation**: Complete user guide and API documentation
10. **Support**: Response time <24 hours for critical issues
11. **Performance**: Launch time <2 seconds on target hardware
12. **Feedback**: User satisfaction score >4.5/5.0 in beta program

## Implementation Status

### Completed (Phase 1: Foundation)
- [x] Project structure with MVVM pattern
- [x] Core data models (FileItem, DirectoryItem, FileSystemObject)
- [x] Basic file system browsing with TreeView and ListView
- [x] MVVM infrastructure setup
- [x] Service layer interfaces (IFileSystemService, IClipboardService, IPreviewService, ISearchService, IUndoRedoService)
- [x] Service layer implementations
- [x] ViewModels (MainWindowViewModel, FileBrowserViewModel, SidebarViewModel, PreviewViewModel, FilePropertiesViewModel)
- [x] Main window XAML with menu bar, toolbar, path bar, and file browser
- [x] Unit tests for core services
- [x] Build scripts (build.sh, run.sh, clean.sh)
- [x] README documentation

### In Progress (Phase 2: Core Functionality)
- [ ] File operations (copy, move, delete, rename) with progress
- [ ] Drag-and-drop implementation
- [ ] Search and filtering capabilities
- [ ] Tab support for multiple locations

### Pending (Phase 3-6)
- [ ] Dual-pane layout
- [ ] Preview service with NativeWebView
- [ ] Customizable sidebar
- [ ] Keyboard shortcuts and accessibility
- [ ] Native menu bar and dock menu
- [ ] Dark mode support
- [ ] System services integration
- [ ] Performance optimization
- [ ] macOS app bundle with Parcel
- [ ] Code signing and notarization
- [ ] Installation package (DMG)
- [ ] Comprehensive test suite
- [ ] Accessibility audit
- [ ] Release preparation

## References

### Core Technologies
- [Avalonia Documentation](https://docs.avaloniaui.net/) - UI framework
- [macOS Human Interface Guidelines](https://developer.apple.com/design/human-interface-guidelines/) - Design patterns
- [.NET Documentation](https://learn.microsoft.com/en-us/dotnet/) - Core framework

### Reference Implementations
- [FileSurfer](https://github.com/JANECEA/FileSurfer/) - Open source reference
- [Helix File Explorer](https://github.com/bolorundurowb/helix-file-explorer) - Modern implementation
- [XFolder](https://github.com/zebrapixel/XFolder) - macOS implementation
- [Zafiro.FileExplorer](https://github.com/SuperJMN-Zafiro/Zafiro.Avalonia.Filesystem.Explorer) - Reusable component

### macOS Development
- [Avalonia macOS Deployment](https://docs.avaloniaui.net/docs/deployment/macos) - Packaging guide
- [macOS File Manager Features](https://support.apple.com/en-euro/guide/mac-help/mchlp2605/mac) - Finder functionality
- [macOS File Manager Alternatives](https://dockshare.io/apps/finder) - Market analysis

### Community Resources
- [Avalonia Discord](https://discord.gg/8gw7MxM) - Developer community
- [Avalonia GitHub](https://github.com/AvaloniaUI/Avalonia) - Source code and issues
- [DEV Community Avalonia Tags](https://dev.to/t/avalonia) - Tutorials and examples

<!-- gortex:communities:start -->
## Community Skills

| Area | Description | Explore |
|------|-------------|---------|
| Macexplorer Services 7 Dirs | 282 symbols | `analyze(operation:"communities", id:"community-3")` |
| Macexplorer Viewmodels 2 Dirs | 191 symbols | `analyze(operation:"communities", id:"community-28")` |
| Macexplorer Services 3 Dirs Pasteasync | 147 symbols | `analyze(operation:"communities", id:"community-13")` |
| Macexplorer Views 3 Dirs | 139 symbols | `analyze(operation:"communities", id:"community-47")` |
| Macexplorer Services 3 Dirs Parse | 138 symbols | `analyze(operation:"communities", id:"community-32")` |
| Macexplorer Services 1 Dirs Archiveservice | 115 symbols | `analyze(operation:"communities", id:"community-17")` |
| Macexplorer Tests Services 6 Dirs | 112 symbols | `analyze(operation:"communities", id:"community-1")` |
| Macexplorer Tests Services 4 Dirs | 90 symbols | `analyze(operation:"communities", id:"community-10")` |
| Macexplorer Mainwindow | 77 symbols | `analyze(operation:"communities", id:"community-53")` |
| Macexplorer Services 4 Dirs Add | 76 symbols | `analyze(operation:"communities", id:"community-49")` |
| Macexplorer Dialogs 3 Dirs | 66 symbols | `analyze(operation:"communities", id:"community-30")` |
| Macexplorer Fullpath | 64 symbols | `analyze(operation:"communities", id:"community-16")` |
| Macexplorer Tests Services 1 Dirs Windowregistryservice | 61 symbols | `analyze(operation:"communities", id:"community-36")` |
| 1 Dirs | 52 symbols | `analyze(operation:"communities", id:"community-0")` |
| Macexplorer Services Movetomactrash | 52 symbols | `analyze(operation:"communities", id:"community-15")` |
| Macexplorer Services 4 Dirs Explorerlocations | 52 symbols | `analyze(operation:"communities", id:"community-14")` |
| Macexplorer Services 1 Dirs Macwindowframehelpercomputesbot | 51 symbols | `analyze(operation:"communities", id:"community-25")` |
| Macexplorer Services Findmenuitembytitle | 47 symbols | `analyze(operation:"communities", id:"community-27")` |
| Macexplorer Services Map | 47 symbols | `analyze(operation:"communities", id:"community-18")` |
| Macexplorer Services Undoredoservice | 45 symbols | `analyze(operation:"communities", id:"community-33")` |

<!-- gortex:communities:end -->
