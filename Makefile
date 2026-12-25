SHELL := bash
.SHELLFLAGS := -o pipefail -c
.SILENT:

INSTALLER_SIGN_IDENTITY := 21E03A44ACC2B48753BABB3DAE9B5F9A9CFF0480

lib:
	go tool sing-ffi build --platform apple $(if $(TARGET),--target $(TARGET))

lib_android:
	go tool sing-ffi build --platform android

lib_windows:
	go tool sing-ffi build --platform csharp

av_windows:
	go run ./cmd/internal/build_windows_av

build_ios:
	xcodebuild build -skipMacroValidation -scheme OpenScreenSharing -configuration Debug -destination 'generic/platform=iOS' | xcbeautify | grep -A 10 -e "Build Succeeded" -e "BUILD FAILED" -e "❌"

release_ios: lib archive_ios upload_ios

archive_ios:
	rm -rf build/OpenScreenSharing-iOS.xcarchive
	xcodebuild archive -skipMacroValidation $(XCODEBUILD_FLAGS) -scheme OpenScreenSharing -configuration Release -destination 'generic/platform=iOS' -archivePath build/OpenScreenSharing-iOS.xcarchive | xcbeautify

upload_ios:
	xcodebuild -exportArchive -archivePath build/OpenScreenSharing-iOS.xcarchive -exportOptionsPlist OpenScreenSharing/Upload.plist

export_ios:
	rm -rf build/OpenScreenSharing-iOS
	xcodebuild -exportArchive -archivePath build/OpenScreenSharing-iOS.xcarchive -exportOptionsPlist OpenScreenSharing/Export.plist -exportPath build/OpenScreenSharing-iOS

build_ios_ipa: lib archive_ios_ipa

# Xcode writes a new timestamp and new random names into every Assets.car it compiles, so CI passes ASSETS_CAR
# to keep shipping the same file until the assets change.
archive_ios_ipa:
	rm -rf build/OpenScreenSharing-Sideload.xcarchive build/Payload build/OpenScreenSharing.ipa
	xcodebuild archive -skipMacroValidation $(XCODEBUILD_FLAGS) -scheme OpenScreenSharing -configuration Release -destination 'generic/platform=iOS' -archivePath build/OpenScreenSharing-Sideload.xcarchive \
		CODE_SIGNING_ALLOWED=NO | xcbeautify
	mkdir build/Payload
	cp -R build/OpenScreenSharing-Sideload.xcarchive/Products/Applications/Screen\ Sharing.app build/Payload/
ifdef ASSETS_CAR
	if [ -f $(ASSETS_CAR) ]; then cp $(ASSETS_CAR) build/Payload/Screen\ Sharing.app/Assets.car; else cp build/Payload/Screen\ Sharing.app/Assets.car $(ASSETS_CAR); fi
endif
	cd build && zip -qry OpenScreenSharing.ipa Payload
	rm -rf build/Payload

altstore_source:
	rm -rf build/altstore
	mkdir -p build/altstore
	"$$(xcode-select -p)/../Applications/Icon Composer.app/Contents/Executables/ictool" OpenScreenSharing/Resources/AppIcon.icon \
		--export-image --output-file build/altstore/icon.png --platform iOS --rendition Default --width 568 --height 568 --scale 1 > /dev/null
	# AltStore draws icons on a white background, clipped to a circle or a height/5 corner radius
	# (AltStore fafd76e, AltStore/Components/AppIconImageView.swift:46-65), so the transparent
	# corners and edge highlight of the exported squircle show up as a white border.
	sips --cropToHeightWidth 512 512 build/altstore/icon.png > /dev/null
	go run ./cmd/internal/build_altstore_source

.PHONY: screenshots_ios
screenshots_ios:
	go run ./cmd/internal/screenshots/ios $(SCREENSHOT_FLAGS)

.PHONY: screenshots_android
screenshots_android:
	go run ./cmd/internal/screenshots/android $(SCREENSHOT_FLAGS)

build_macos:
	xcodebuild build -skipMacroValidation -scheme OpenScreenSharing -configuration Debug -destination 'generic/platform=macOS' | xcbeautify | grep -A 10 -e "Build Succeeded" -e "BUILD FAILED" -e "❌"

release_macos: lib archive_macos export_macos build_macos_pkg notarize_macos_pkg

archive_macos:
	rm -rf build/OpenScreenSharing-macOS.xcarchive
	xcodebuild archive -skipMacroValidation $(XCODEBUILD_FLAGS) -scheme OpenScreenSharing -configuration Release -destination 'generic/platform=macOS' -archivePath build/OpenScreenSharing-macOS.xcarchive | xcbeautify

export_macos:
	rm -rf build/OpenScreenSharing-macOS
	xcodebuild -exportArchive -archivePath build/OpenScreenSharing-macOS.xcarchive -exportOptionsPlist OpenScreenSharing/ExportDeveloperID.plist -exportPath build/OpenScreenSharing-macOS

build_macos_pkg:
	rm -rf build/pkgroot build/component.pkg build/OpenScreenSharing.pkg
	mkdir -p build/pkgroot
	ditto "build/OpenScreenSharing-macOS/Open Screen Sharing.app" "build/pkgroot/Open Screen Sharing.app"
	pkgbuild --root build/pkgroot \
		--component-plist OpenScreenSharing/component.plist \
		--scripts OpenScreenSharing/PackageScripts \
		--identifier io.nekohasekai.screensharing \
		--install-location /Applications \
		--min-os-version 14.0 \
		--compression latest \
		build/component.pkg
	productbuild --distribution OpenScreenSharing/distribution.xml \
		--package-path build \
		--sign "$(INSTALLER_SIGN_IDENTITY)" \
		build/OpenScreenSharing.pkg
	rm -rf build/pkgroot build/component.pkg

notarize_macos_pkg:
	xcrun notarytool submit build/OpenScreenSharing.pkg --wait --keychain-profile "notarytool-password"
	xcrun stapler staple build/OpenScreenSharing.pkg

build_android:
	./gradlew :OpenScreenSharingAndroid:assembleDebug --console=plain 2>&1 | grep -A 3 -e "^e: " -e "BUILD SUCCESSFUL" -e "BUILD FAILED" -e "What went wrong"

install_android:
	./gradlew :OpenScreenSharingAndroid:installDebug --console=plain 2>&1 | grep -A 3 -e "^e: " -e "BUILD SUCCESSFUL" -e "BUILD FAILED" -e "What went wrong"

release_android: lib_android strings_android archive_android upload_android

upload_android:
	./gradlew :OpenScreenSharingAndroid:publishReleaseBundle --console=plain -q $(GRADLE_FLAGS)

archive_android:
	rm -f build/OpenScreenSharing-*.apk
	./gradlew :OpenScreenSharingAndroid:assembleRelease --console=plain -q $(GRADLE_FLAGS)
	mkdir -p build
	for abi in arm64-v8a armeabi-v7a x86_64 universal; do \
		cp OpenScreenSharingAndroid/build/outputs/apk/release/OpenScreenSharing-$$abi-release.apk build/OpenScreenSharing-$$abi.apk; \
	done

strings_android:
	go run ./cmd/internal/build_android_strings

strings_windows:
	go run ./cmd/internal/build_windows_strings

WINDOWS_PROJECT := OpenScreenSharingWindows/OpenScreenSharingWindows.csproj
WINDOWS_ARCHES := x64 arm64
WINDOWS_BUILD_NUMBER ?= 0

.PHONY: $(addprefix publish_windows_,$(WINDOWS_ARCHES)) $(addprefix build_windows_installer_,$(WINDOWS_ARCHES)) $(addprefix build_windows_portable_,$(WINDOWS_ARCHES)) $(addprefix archive_windows_,$(WINDOWS_ARCHES))

build_windows:
	dotnet build $(WINDOWS_PROJECT) -c Debug --ucr 2>&1 | grep -A 3 -e ": error " -e "Build succeeded" -e "Build FAILED"

release_windows: lib_windows av_windows strings_windows archive_windows

archive_windows: $(addprefix archive_windows_,$(WINDOWS_ARCHES))

$(addprefix archive_windows_,$(WINDOWS_ARCHES)): archive_windows_%: publish_windows_% build_windows_installer_% build_windows_portable_%

$(addprefix publish_windows_,$(WINDOWS_ARCHES)): publish_windows_%:
	set -e; \
	version="$${WINDOWS_VERSION:-$$(dotnet msbuild $(WINDOWS_PROJECT) -getProperty:Version | tr -d '\r')}"; \
	rm -rf build/OpenScreenSharing-windows-$*; \
	dotnet publish $(WINDOWS_PROJECT) -c Release -r win-$* -o build/OpenScreenSharing-windows-$* -p:Version=$$version -p:BuildNumber=$(WINDOWS_BUILD_NUMBER)

$(addprefix build_windows_installer_,$(WINDOWS_ARCHES)): build_windows_installer_%:
	set -e; \
	version="$${WINDOWS_VERSION:-$$(dotnet msbuild $(WINDOWS_PROJECT) -getProperty:Version | tr -d '\r')}"; \
	rm -f build/OpenScreenSharing-$*-setup.exe; \
	makensis -V2 -INPUTCHARSET UTF8 -DVERSION=$$version -DBUILD_NUMBER=$(WINDOWS_BUILD_NUMBER) -DARCH=$* \
		-DSOURCE_DIR=../../build/OpenScreenSharing-windows-$* \
		-DOUTPUT=../../build/OpenScreenSharing-$*-setup.exe \
		OpenScreenSharingWindows/Installer/OpenScreenSharing.nsi

$(addprefix build_windows_portable_,$(WINDOWS_ARCHES)): build_windows_portable_%:
	rm -rf build/portable-$* build/OpenScreenSharing-$*-portable.zip
	mkdir -p build/portable-$*
	cp -R build/OpenScreenSharing-windows-$* build/portable-$*/OpenScreenSharing
	mkdir build/portable-$*/OpenScreenSharing/data
	"$${SYSTEMROOT:-$$SystemRoot}/System32/tar.exe" -a -cf build/OpenScreenSharing-$*-portable.zip -C build/portable-$* OpenScreenSharing
	rm -rf build/portable-$*

fmt:
	gofumpt -l -w cmd libsharing internal
	go run ./cmd/internal/format_xcstrings $$(find OpenScreenSharing -name '*.xcstrings') OpenScreenSharingAndroid/Localizable.xcstrings OpenScreenSharingWindows/Localizable.xcstrings
	./gradlew spotlessApply --console=plain -q
