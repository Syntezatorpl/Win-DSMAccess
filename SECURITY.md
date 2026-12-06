# Security

## Reporting a vulnerability

Please do not report security problems in public issues. Report them privately on GitHub: open the Security tab of this repository and
choose "Report a vulnerability". Describe the problem and how to reproduce it, and give the program version, your Windows version and your
DSM version. Do not include real passwords, session IDs, device tokens or QuickConnect IDs.

Please allow time for a fix before you disclose the problem publicly. Security fixes are released as a new version of the program; only
the latest version is supported.

Problems in DSM itself or in Synology's QuickConnect service belong to Synology. Please report them to Synology.

## What the program stores and where

By default the program stores nothing: the session stays in memory, and the program signs out of DSM when it closes. The sign-in window
has four separate options, all off for a new connection: "Save profile", "Remember password", "Keep me signed in after closing" and
"Trust this device". Every secret needs the saved profile. After a successful sign-in, exactly the checked items are stored and the
unchecked ones are deleted.

Stored items are kept in Windows Credential Manager as generic credentials of the current Windows user on this computer. They do not roam
to other computers. Their names start with `math65.dsmaccess.`, the names used by the original macOS program:

- `math65.dsmaccess.profile`: the address, the user name, the profile name and whether a password is remembered. No password.
- `math65.dsmaccess.password`: the password, with "Remember password".
- `math65.dsmaccess.session`: the DSM session ID and SynoToken, with "Keep me signed in after closing". The program then does not sign out
  when it closes; "Sign out" ends the session on the NAS and deletes the stored copy.
- `math65.dsmaccess.deviceToken`: the device token, with "Trust this device". The program requests it from DSM and sends it only when this
  option is checked. It lets later sign-ins skip the 2FA code. DSM also records the trusted device; revoke it in DSM.
- `math65.dsmaccess.serverTrust`: the SHA-256 fingerprints of accepted certificates, one per host and port (see the next section).

Windows protects these items with your Windows account. Any program that runs under the same Windows account can read them, so remember
a password only on a computer and an account you trust. In some network or service sessions Credential Manager is not available; the
program then reports an error and does not treat the store as empty.

Stored data is deleted in the sign-in window, which opens at start or with File, Change profile in the module list. Choose the profile,
then "Forget sign-in data" or "Delete profile".

- "Forget sign-in data" deletes the password, the session and the device token of the account. The profile and the accepted certificate
  stay.
- "Delete profile" deletes the profile together with the password, the session and the device token of its account.

The settings file `%APPDATA%\DSMAccess\settings.json` holds no secrets, only the interface language, the last used profile and the
update preferences. The program writes no log files of its own. Apart from the settings file it writes only the files you choose to
download or save, and an update you choose to install (see the next section).

## Updates

- At start, unless this is turned off in the program settings, and with Help, Check for updates, the program reads the list of releases
  of `Syntezatorpl/Win-DSMAccess` from the GitHub API over HTTPS, with the usual certificate checks of Windows. The request has no
  account, no token and no identifier of the computer, only the User-Agent `DSMAccess-for-Windows/<version>`. GitHub sees the IP address
  of the computer, as with any web request.
- Nothing is downloaded or installed until you choose "Download and install". The file is downloaded only from the release download
  address of the repository, and it is used only when its size and SHA-256 equal the values GitHub gives for it. This shows that the
  file arrived whole from the release. It does not show who built it: the files are not code-signed, so anyone who can publish a
  release in the repository can publish an update.
- The download, an extracted ZIP package and a copy of the program that installs the update are in `%TEMP%\DSMAccess-update-<guid>`,
  which is deleted afterwards. The installer runs with the rights of your Windows account (it installs for the current user only, without
  administrator rights). Installing over a copy from the ZIP file moves each replaced file into a backup folder in the program folder
  first and puts it back if the installation fails.
- The environment variable `DSMACCESS_UPDATE_SOURCE` can turn updates off (`off`) or point the check to a test server on this computer
  (`http://127.0.0.1:<port>/` or `http://localhost:<port>/`). Any other value turns updates off. It is meant for tests.

When you copy a password, the program asks Windows clipboard history, cloud clipboard and clipboard monitors to skip it. Not every
program honors this request.

## Certificates

The program connects over HTTPS by default.

- A certificate that Windows trusts for the address is accepted without a question.
- If the only problems are an untrusted issuer (for example a self-signed certificate or a private certificate authority), a name that
  does not match the address, or the validity period, the program shows the certificate: its problems, host, port, subject, issuer,
  validity dates and SHA-256 fingerprint. Enter and Esc reject it. Compare the fingerprint with the one shown in DSM before you accept.
- Accepting stores the fingerprint for that host and port at once, also when you do not save a profile. The exception covers exactly
  that certificate on that host and port; another certificate, host or port is checked again.
- This is a limited exception, not strict pinning: a certificate that Windows trusts is accepted without looking at the stored
  fingerprint.
- A revoked or explicitly distrusted certificate, any other chain defect and a missing certificate are refused and never offered for
  acceptance.
- The program does not check certificate revocation lists.

Deleting a profile also deletes the accepted certificate of its host and port, but only when no other saved profile uses the same host and
port; otherwise the certificate stays and the program says how many profiles still use it. A certificate accepted for an address without
a saved profile stays in Credential Manager; you can delete it there (`math65.dsmaccess.serverTrust/<host>:<port>`). A renewed
certificate has a new fingerprint, so the program asks about it again.

Redirects are followed only for requests without a body (GET and HEAD), only to the same scheme, host and port, and at most three times.
A request that carries a password, a form or a file is never sent again, and cookies and authorization headers are not copied to a
redirect.

## http:// addresses

An unencrypted connection is possible only for an address that you type or save with `http://`. Before every sign-in to such an address
the program asks for consent; the consent is never stored, and Enter and Esc cancel. Over HTTP the password, 2FA codes, the session ID,
the SynoToken, files and account passwords can be read and changed on the network, and the container terminal uses an unencrypted
WebSocket (`ws://`). The password, the session and the device token of an http:// address are stored only when you also choose this in
the consent dialog. QuickConnect never uses HTTP, and a redirect never switches from HTTPS to HTTP.

## QuickConnect

For an address written as `qc:<ID>`, the program asks Synology's QuickConnect servers for routes to the NAS: first
`global.quickconnect.to`, then the server it names, which must be under `quickconnect.to` or `quickconnect.cn`. These requests carry the
QuickConnect ID, never your user name or password.

Before the program sends any sign-in data, a route has to pass two checks:

- It is an HTTPS address under `quickconnect.to` or `quickconnect.cn` whose certificate Windows trusts. No certificate exception is
  offered here. The relay IP address from the QuickConnect answer is never contacted directly.
- It proves that it is the requested NAS: its answer must carry the identifier that matches the server ID given by the QuickConnect
  server. Redirects during this check are allowed only within the same scheme, host and port.

If no route passes, the sign-in stops and nothing is sent. With a relay route the connection passes through Synology's relay servers.

## The program's own TLS client

Windows 10 cannot use TLS 1.3 as a client, but DSM can be set to accept only TLS 1.3. When the Windows TLS handshake fails for such a
protocol reason, the program repeats the request with its own TLS 1.2 and 1.3 client, built on BouncyCastle.Cryptography, and keeps using
it for that connection.

- The certificate rules are the same on both paths: the Windows certificate store as the trust anchor, the server authentication purpose,
  the host name check, the same exceptions as above, and no revocation check. A certificate problem never switches to the own client.
- The own client connects only directly. If the Windows proxy settings send the NAS address through a proxy, it refuses the request
  instead of going around the proxy. Add a proxy exception for the NAS address or enable TLS 1.2 in DSM.
- Plain http:// requests never use it.
