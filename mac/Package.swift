// swift-tools-version:5.9
import PackageDescription

let package = Package(
    name: "SilkyScroll",
    platforms: [.macOS(.v13)],
    targets: [
        .executableTarget(
            name: "SilkyScroll",
            path: "Sources/SilkyScroll",
            linkerSettings: [
                .linkedFramework("AppKit"),
                .linkedFramework("SwiftUI"),
                .linkedFramework("IOKit"),
                .linkedFramework("ServiceManagement"),
                .linkedFramework("ApplicationServices"),
            ]
        )
    ]
)
