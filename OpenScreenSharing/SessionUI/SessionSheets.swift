import Perception
import SwiftUI

struct CredentialsView: View {
    let prompt: CredentialPrompt
    let computerName: String
    let onSubmit: (SessionCredentials, Bool) -> Void
    let onCancel: () -> Void

    @State private var username: String
    @State private var password = ""
    @State private var remember: Bool
    @State private var task: Task<Void, Never>?
    @State private var alert: AlertState?
    @FocusState private var focusedField: SignInField?
    @Environment(\.dismiss) private var dismiss

    init(
        prompt: CredentialPrompt, computerName: String, onSubmit: @escaping (SessionCredentials, Bool) -> Void,
        onCancel: @escaping () -> Void
    ) {
        self.prompt = prompt
        self.computerName = computerName
        self.onSubmit = onSubmit
        self.onCancel = onCancel
        _username = State(initialValue: prompt.username)
        _remember = State(initialValue: prompt.remembers)
    }

    private var asksForUsername: Bool {
        if case .account = prompt.form { return true }
        return false
    }

    private var allowsRequest: Bool {
        prompt.form == .account(allowsRequest: true)
    }

    private var credentials: SessionCredentials? {
        SignInFields.credentials(asksForUsername: asksForUsername, username: username, password: password)
    }

    var body: some View {
        NavigationStackCompat {
            ScrollViewReader { scroller in
                SheetForm(Text(verbatim: computerName)) {
                    SignInFields(
                        computerName: computerName, asksForUsername: asksForUsername, username: $username, password: $password,
                        isSigningIn: task != nil,
                        problem: prompt.failure.map {
                            SetupProblem(
                                $0, computerName: computerName, remoteProtocol: prompt.server.remoteProtocol, asksForUsername: asksForUsername)
                        },
                        focusedField: $focusedField, signIn: signIn
                    )
                    if asksForUsername {
                        Section {
                            Toggle("Remember Password", isOn: $remember)
                        }
                    }
                    if prompt.server.authentication.account {
                        OtherConnectionSection(computerID: prompt.computerID, signIn: signIn(with:))
                    }
                    if allowsRequest {
                        Section {
                            Button("Ask for Permission Instead", action: askForPermission)
                        } footer: {
                            Text("Someone at the Mac needs to accept.")
                        }
                    }
                }
                .disabled(task != nil)
                #if os(macOS)
                .frame(width: 420)
                .fixedSize(horizontal: false, vertical: true)
                #endif
                .toolbar {
                    ToolbarItem(placement: .cancellationAction) {
                        Button("Cancel", role: .cancel) {
                            onCancel()
                            dismiss()
                        }
                    }
                    ToolbarItem(placement: .confirmationAction) {
                        Button("Sign In", role: .confirmCompat, action: signIn)
                            .disabled(task != nil || credentials == nil)
                    }
                }
                .alert($alert)
                .onAppear {
                    let field = SignInFields.initialField(asksForUsername: asksForUsername, username: username)
                    if field == .password {
                        scroller.scrollTo(SignInField.password)
                    }
                    Task { focusedField = field }
                }
                .onDisappear {
                    task?.cancel()
                    task = nil
                }
            }
        }
    }

    private func signIn() {
        guard task == nil, let credentials else { return }
        onSubmit(credentials, remember)
        dismiss()
    }

    private func signIn(with account: SessionCredentials) {
        guard task == nil else { return }
        task = Task {
            let result = await ServerProber.checkLogin(
                prompt.server, credentials: account, allowsUnverifiedLogin: prompt.allowsUnverifiedLogin)
            guard !Task.isCancelled else { return }
            task = nil
            if case .failure(let failure) = result {
                switch failure.kind {
                case .unverifiedServer, .certificateChanged:
                    break
                default:
                    alert = AlertState(failure, computerName: computerName, remoteProtocol: prompt.server.remoteProtocol)
                    return
                }
            }
            onSubmit(account, remember)
            dismiss()
        }
    }

    private func askForPermission() {
        onSubmit(.askForPermission(username: username.trimmingCharacters(in: .whitespaces)), remember)
        dismiss()
    }
}

struct OtherConnectionSection: View {
    let computerID: UUID?
    let signIn: (SessionCredentials) -> Void

    private let store = ComputerStore.shared

    private var computers: [Computer] {
        let saved = store.computers.filter { $0.authenticates && !$0.username.isEmpty && !$0.password.isEmpty }
        var seen = Set(saved.filter { $0.id == computerID }.map(\.savedAccount))
        return saved.filter { seen.insert($0.savedAccount).inserted }
    }

    var body: some View {
        WithPerceptionTracking {
            let computers = computers
            if !computers.isEmpty {
                Section {
                    ForEach(computers) { computer in
                        Button {
                            signIn(computer.savedAccount)
                        } label: {
                            ComputerRow(name: computer.displayName, detail: computer.username, device: computer.device)
                        }
                        #if os(macOS)
                        .buttonStyle(.plain)
                        #endif
                        .foregroundStyle(.primary)
                    }
                } header: {
                    Text("Use User Name and Password from Another Connection")
                        .textCase(nil)
                }
            }
        }
    }
}

extension Computer {
    fileprivate var savedAccount: SessionCredentials {
        .account(username: username, password: password)
    }
}
