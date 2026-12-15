import SwiftUI

struct SetupProblem {
    var summary: String
    var error = ""
}

extension SetupProblem {
    init(_ failure: SessionFailure, computerName: String, remoteProtocol: RemoteProtocol, asksForUsername: Bool) {
        if failure.kind == .authenticationFailed {
            summary =
                asksForUsername
                ? String(localized: "The user name or password is incorrect.") : String(localized: "The password is incorrect.")
            error = failure.message
        } else if let reason = failure.presentation(computerName: computerName, remoteProtocol: remoteProtocol).reason {
            summary = reason
        } else {
            summary = String(localized: "Connection failed.")
            error = failure.message
        }
    }
}

struct SetupProblemView: View {
    let problem: SetupProblem

    var body: some View {
        VStack(alignment: .leading, spacing: 4) {
            Text(problem.summary)
                .foregroundStyle(.red)
            if !problem.error.isEmpty {
                Text(problem.error)
                    .textSelection(.enabled)
            }
        }
    }
}

enum SignInField {
    case username
    case password
}

struct SignInFields: View {
    let computerName: String
    let asksForUsername: Bool
    @Binding var username: String
    @Binding var password: String
    let isSigningIn: Bool
    let problem: SetupProblem?
    let focusedField: FocusState<SignInField?>.Binding
    let signIn: () -> Void

    static func credentials(asksForUsername: Bool, username: String, password: String) -> SessionCredentials? {
        let username = username.trimmingCharacters(in: .whitespaces)
        if asksForUsername {
            return username.isEmpty ? nil : .account(username: username, password: password)
        }
        return password.isEmpty ? nil : .vncPassword(password)
    }

    static func initialField(asksForUsername: Bool, username: String) -> SignInField {
        asksForUsername && username.trimmingCharacters(in: .whitespaces).isEmpty ? .username : .password
    }

    var body: some View {
        Section {
            if asksForUsername {
                TextField("User Name", text: $username)
                    .textContentType(.oneTimeCode)
                    #if os(iOS)
                    .textInputAutocapitalization(.never)
                    #endif
                    .autocorrectionDisabled()
                    .focused(focusedField, equals: .username)
                    .submitLabel(.next)
                    .onSubmit { focusedField.wrappedValue = .password }
            }
            SecureField("Password", text: $password)
                .textContentType(.oneTimeCode)
                .focused(focusedField, equals: .password)
                .submitLabel(.go)
                .onSubmit(signIn)
                .id(SignInField.password)
        } footer: {
            if isSigningIn {
                InlineProgress("Signing In…")
            } else if let problem {
                SetupProblemView(problem: problem)
            } else if asksForUsername {
                Text("Enter the user name and password to sign in to “\(computerName)”.")
            } else {
                Text("Enter the password to sign in to “\(computerName)”.")
            }
        }
    }
}
