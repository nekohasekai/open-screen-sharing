package libsharing

import (
	"bytes"
	"context"
	"encoding/base64"
	"encoding/json"
	"io"
	"math/rand/v2"
	"net"
	"net/http"
	"net/netip"
	"slices"
	"strconv"
	"strings"
	"sync"
	"time"

	"github.com/sagernet/sing/common"
	"golang.org/x/crypto/ssh"
	"golang.org/x/net/dns/dnsmessage"

	"github.com/nekohasekai/open-screen-sharing/internal/utf16le"
)

const (
	sshDefaultPort    = 22
	sshDialTimeout    = 3 * time.Second
	sshCommandTimeout = 6 * time.Second
	suggestTimeout    = 8 * time.Second
	quad100Timeout    = 1500 * time.Millisecond
	magicDNSSuffixMax = 16
)

var (
	tailscaleIPv4Prefix = netip.MustParsePrefix("100.64.0.0/10")
	tailscaleIPv6Prefix = netip.MustParsePrefix("fd7a:115c:a1e0::/48")
	quad100             = netip.MustParseAddr("100.100.100.100")
	quad100DNS          = netip.AddrPortFrom(quad100, 53).String()
)

func isTailscaleIPv4(addr netip.Addr) bool {
	return tailscaleIPv4Prefix.Contains(addr) && addr != quad100
}

const unixTailscaleProbeScript = `
if [ -L /Library/Tailscale/ipnport ]; then
	port=$(readlink /Library/Tailscale/ipnport 2>/dev/null)
	token=$(cat "/Library/Tailscale/sameuserproof-$port" 2>/dev/null)
	if [ -n "$port" ] && [ -n "$token" ]; then
		out=$(curl -fsS -m 2 -u ":$token" "http://127.0.0.1:$port/localapi/v0/status?peers=false" 2>/dev/null)
		if [ -n "$out" ]; then
			printf '%s\n' "$out"
			exit 0
		fi
	fi
fi
for bin in \
	/Applications/Tailscale.app/Contents/MacOS/Tailscale \
	/opt/homebrew/bin/tailscale \
	/usr/local/bin/tailscale \
	/usr/bin/tailscale \
	/snap/bin/tailscale \
	/run/current-system/sw/bin/tailscale \
	tailscale
do
	if command -v "$bin" >/dev/null 2>&1 || [ -x "$bin" ]; then
		out=$(TAILSCALE_BE_CLI=true TERM=dumb "$bin" status --json --peers=false 2>/dev/null)
		if [ -n "$out" ]; then
			printf '%s\n' "$out"
			exit 0
		fi
	fi
done
`

const windowsTailscaleProbeScript = `
$bin = Join-Path $env:ProgramFiles 'Tailscale\tailscale.exe'
if (Test-Path $bin) {
	& $bin status --json --peers=false 2>$null
}
`

type RouteProbe struct {
	Index int32
	Probe ServerProbe
}

//ffi:async
func ResolveRoute(ctx context.Context, remoteProtocol int32, targets []string, trustedFingerprint string, checksOwnScreen bool) (RouteProbe, error) {
	ctx, cancel := context.WithCancel(ctx)
	defer cancel()
	results := make(chan RouteProbe, len(targets))
	var pending int
	for index, target := range targets {
		host, portString, err := net.SplitHostPort(target)
		if err != nil {
			continue
		}
		port, err := strconv.Atoi(portString)
		if err != nil || port <= 0 || port > 65535 {
			continue
		}
		pending++
		go func() {
			results <- RouteProbe{Index: int32(index), Probe: probe(ctx, remoteProtocol, host, int32(port), checksOwnScreen)}
		}()
	}
	if pending == 0 {
		return RouteProbe{Probe: ServerProbe{ErrorCode: ErrorHostNotFound}}, ctx.Err()
	}

	var untrustedMatch *RouteProbe
	var failures []RouteProbe
	for range pending {
		select {
		case result := <-results:
			if result.Probe.ErrorCode == ErrorNone {
				if trustedFingerprint == "" || result.Probe.Fingerprint == "" || strings.EqualFold(result.Probe.Fingerprint, trustedFingerprint) {
					return result, ctx.Err()
				}
				if untrustedMatch == nil {
					result.Probe.ErrorCode = ErrorCertificateChanged
					untrustedMatch = &result
				}
				continue
			}
			failures = append(failures, result)
		case <-ctx.Done():
			return RouteProbe{}, ctx.Err()
		}
	}
	if untrustedMatch != nil {
		return *untrustedMatch, ctx.Err()
	}
	common.SortBy(failures, func(item RouteProbe) int32 { return item.Index })
	for _, code := range []int32{ErrorOwnScreen, ErrorCertificateChanged, ErrorUnsupportedServer} {
		if index := slices.IndexFunc(failures, func(item RouteProbe) bool { return item.Probe.ErrorCode == code }); index >= 0 {
			return failures[index], ctx.Err()
		}
	}
	if index := slices.IndexFunc(failures, func(item RouteProbe) bool {
		return item.Probe.ErrorCode != ErrorNetwork && item.Probe.ErrorCode != ErrorHostNotFound
	}); index >= 0 {
		return failures[index], ctx.Err()
	}
	return failures[0], ctx.Err()
}

//ffi:async
func SuggestTailscaleAddresses(
	parent context.Context,
	remoteProtocol int32,
	defaultPort int32,
	name string,
	existingHosts []string,
	trustedFingerprint string,
	sshHost string,
	username string,
	password string,
) ([]string, error) {
	ctx, cancel := context.WithTimeout(parent, suggestTimeout)
	defer cancel()

	existing := common.FilterNotDefault(existingHosts)
	existingNormalized := common.Map(existing, normalizeHost)
	existingIPs := make(map[netip.Addr]bool)
	for _, host := range existingNormalized {
		if addr, err := netip.ParseAddr(host); err == nil {
			existingIPs[addr.Unmap()] = true
		} else if isTailscaleDomain(host) {
			if addr, ok := lookupQuad100A(ctx, host); ok {
				existingIPs[addr] = true
			}
		}
	}

	var (
		access            sync.Mutex
		discovered        []string
		discoveredIPIndex = make(map[netip.Addr]int)
		waitGroup         sync.WaitGroup
	)
	record := func(host string, ips []netip.Addr) {
		normalized := normalizeHost(host)
		if slices.Contains(existingNormalized, normalized) || slices.ContainsFunc(ips, func(ip netip.Addr) bool { return existingIPs[ip] }) {
			return
		}
		access.Lock()
		defer access.Unlock()
		if slices.ContainsFunc(discovered, func(saved string) bool { return normalizeHost(saved) == normalized }) {
			return
		}
		for _, ip := range ips {
			if existingIndex, found := discoveredIPIndex[ip]; found {
				if isIPAddress(discovered[existingIndex]) && !isIPAddress(host) {
					discovered[existingIndex] = host
				}
				return
			}
		}
		for _, ip := range ips {
			discoveredIPIndex[ip] = len(discovered)
		}
		discovered = append(discovered, host)
	}

	if sshHost != "" && username != "" && password != "" {
		waitGroup.Go(func() {
			host, ips := probeTailscaleOverSSH(ctx, sshHost, username, password)
			if host != "" {
				record(host, ips)
			}
		})
	}
	waitGroup.Go(func() {
		host, ip := probeTailscaleViaMagicDNS(ctx, remoteProtocol, defaultPort, name, existing, trustedFingerprint)
		if host != "" {
			record(host, []netip.Addr{ip})
		}
	})
	waitGroup.Wait()
	return discovered, parent.Err()
}

func isIPAddress(host string) bool {
	_, err := netip.ParseAddr(host)
	return err == nil
}

type tailscaleStatusJSON struct {
	BackendState   string `json:"BackendState"`
	CurrentTailnet *struct {
		MagicDNSEnabled bool `json:"MagicDNSEnabled"`
	} `json:"CurrentTailnet"`
	Self *struct {
		DNSName      string   `json:"DNSName"`
		TailscaleIPs []string `json:"TailscaleIPs"`
	} `json:"Self"`
}

func probeTailscaleOverSSH(ctx context.Context, host, username, password string) (string, []netip.Addr) {
	dialCtx, cancel := context.WithTimeout(ctx, sshDialTimeout)
	defer cancel()
	address := net.JoinHostPort(host, strconv.Itoa(sshDefaultPort))
	conn, err := new(net.Dialer).DialContext(dialCtx, "tcp", address)
	if err != nil {
		return "", nil
	}
	defer conn.Close()
	sshCtx, sshCancel := context.WithTimeout(ctx, sshCommandTimeout)
	defer sshCancel()
	defer context.AfterFunc(sshCtx, func() { _ = conn.Close() })()
	config := &ssh.ClientConfig{
		User: username,
		Auth: []ssh.AuthMethod{
			ssh.Password(password),
			ssh.KeyboardInteractive(func(_, _ string, questions []string, _ []bool) ([]string, error) {
				if len(questions) != 1 {
					return nil, nil
				}
				return []string{password}, nil
			}),
		},
		HostKeyCallback: ssh.InsecureIgnoreHostKey(),
		Timeout:         sshDialTimeout,
	}
	sshConn, channels, requests, err := ssh.NewClientConn(conn, address, config)
	if err != nil {
		return "", nil
	}
	client := ssh.NewClient(sshConn, channels, requests)
	defer client.Close()
	session, err := client.NewSession()
	if err != nil {
		return "", nil
	}
	defer session.Close()

	var stdout bytes.Buffer
	session.Stdout = &stdout
	if strings.Contains(strings.ToLower(string(sshConn.ServerVersion())), "windows") {
		err = session.Run("powershell -NoProfile -NonInteractive -EncodedCommand " + encodePowerShellCommand(windowsTailscaleProbeScript))
	} else {
		session.Stdin = strings.NewReader(unixTailscaleProbeScript)
		err = session.Run("/bin/sh -s")
	}
	if err != nil && stdout.Len() == 0 {
		return "", nil
	}
	return parseTailscaleStatusOutput(stdout.Bytes())
}

func encodePowerShellCommand(script string) string {
	return base64.StdEncoding.EncodeToString(utf16le.Append(nil, script))
}

func parseTailscaleStatusOutput(output []byte) (string, []netip.Addr) {
	start := bytes.IndexByte(output, '{')
	end := bytes.LastIndexByte(output, '}')
	if start < 0 || end <= start {
		return "", nil
	}
	var status tailscaleStatusJSON
	if json.Unmarshal(output[start:end+1], &status) != nil || status.Self == nil {
		return "", nil
	}
	if status.BackendState != "" && status.BackendState != "Running" {
		return "", nil
	}
	var ips []netip.Addr
	var ipv4 string
	for _, raw := range status.Self.TailscaleIPs {
		addr, err := netip.ParseAddr(strings.TrimSpace(raw))
		if err != nil {
			continue
		}
		addr = addr.Unmap()
		if isTailscaleIPv4(addr) {
			ips = append(ips, addr)
			if ipv4 == "" {
				ipv4 = addr.String()
			}
		} else if tailscaleIPv6Prefix.Contains(addr) {
			ips = append(ips, addr)
		}
	}
	dnsName := strings.TrimSuffix(strings.TrimSpace(status.Self.DNSName), ".")
	if status.CurrentTailnet != nil && status.CurrentTailnet.MagicDNSEnabled && dnsName != "" {
		return dnsName, ips
	}
	return ipv4, ips
}

func probeTailscaleViaMagicDNS(
	ctx context.Context,
	protocol int32,
	defaultPort int32,
	name string,
	existingHosts []string,
	trustedFingerprint string,
) (string, netip.Addr) {
	suffix := discoverTailnetSuffix(ctx)
	if suffix == "" {
		return "", netip.Addr{}
	}
	var stems []string
	addStem := func(raw string) {
		stem := sanitizeTailscaleHostname(raw)
		if stem == "" {
			return
		}
		if !slices.Contains(stems, stem) {
			stems = append(stems, stem)
		}
		if dash := strings.LastIndexByte(stem, '-'); dash > 0 {
			if _, err := strconv.Atoi(stem[dash+1:]); err == nil {
				base := stem[:dash]
				if base != "" && !slices.Contains(stems, base) {
					stems = append(stems, base)
				}
			}
		}
	}
	addStem(name)
	for _, host := range existingHosts {
		host = normalizeHost(host)
		if isIPAddress(host) {
			continue
		}
		label, _, _ := strings.Cut(host, ".")
		addStem(label)
	}
	if len(stems) == 0 {
		return "", netip.Addr{}
	}

	fingerprint := trustedFingerprint
	if fingerprint == "" && len(existingHosts) > 0 {
		fingerprint = probe(ctx, protocol, existingHosts[0], defaultPort, false).Fingerprint
	}
	if fingerprint == "" {
		return "", netip.Addr{}
	}

	var fqdns []string
	for _, stem := range stems {
		fqdns = append(fqdns, stem+"."+suffix)
		for index := 1; index <= magicDNSSuffixMax; index++ {
			fqdns = append(fqdns, stem+"-"+strconv.Itoa(index)+"."+suffix)
		}
	}

	type resolvedCandidate struct {
		fqdn string
		addr netip.Addr
	}
	resolved := make(chan resolvedCandidate, len(fqdns))
	var dnsGroup sync.WaitGroup
	for _, fqdn := range fqdns {
		dnsGroup.Go(func() {
			if addr, ok := lookupQuad100A(ctx, fqdn); ok {
				resolved <- resolvedCandidate{fqdn: fqdn, addr: addr}
			}
		})
	}
	dnsGroup.Wait()
	close(resolved)

	probeCtx, cancel := context.WithCancel(ctx)
	defer cancel()
	matched := make(chan resolvedCandidate, 1)
	var probeGroup sync.WaitGroup
	for item := range resolved {
		probeGroup.Go(func() {
			result := probe(probeCtx, protocol, item.addr.String(), defaultPort, false)
			if result.ErrorCode == ErrorNone && strings.EqualFold(result.Fingerprint, fingerprint) {
				select {
				case matched <- item:
					cancel()
				default:
				}
			}
		})
	}
	probeGroup.Wait()
	close(matched)
	winner, found := <-matched
	if !found {
		return "", netip.Addr{}
	}
	return winner.fqdn, winner.addr
}

func discoverTailnetSuffix(ctx context.Context) string {
	selfIP := queryQuad100SelfIP(ctx)
	if !selfIP.IsValid() {
		return ""
	}
	octets := selfIP.As4()
	arpa := strconv.Itoa(int(octets[3])) + "." + strconv.Itoa(int(octets[2])) + "." +
		strconv.Itoa(int(octets[1])) + "." + strconv.Itoa(int(octets[0])) + ".in-addr.arpa."
	ptr := strings.TrimSuffix(lookupQuad100PTR(ctx, arpa), ".")
	_, suffix, ok := strings.Cut(ptr, ".")
	if !ok || !isTailscaleDomain(suffix) {
		return ""
	}
	return suffix
}

func queryQuad100SelfIP(ctx context.Context) netip.Addr {
	if conn, err := net.Dial("udp4", quad100DNS); err == nil {
		local := conn.LocalAddr().(*net.UDPAddr).AddrPort().Addr().Unmap()
		_ = conn.Close()
		if isTailscaleIPv4(local) {
			return local
		}
	}
	if addresses, err := net.InterfaceAddrs(); err == nil {
		for _, item := range addresses {
			ipNet, isIPNet := item.(*net.IPNet)
			if !isIPNet {
				continue
			}
			if addr, ok := netip.AddrFromSlice(ipNet.IP); ok && isTailscaleIPv4(addr.Unmap()) {
				return addr.Unmap()
			}
		}
	}
	httpCtx, cancel := context.WithTimeout(ctx, quad100Timeout)
	defer cancel()
	req, err := http.NewRequestWithContext(httpCtx, http.MethodGet, "http://"+quad100.String()+"/", nil)
	if err != nil {
		return netip.Addr{}
	}
	resp, err := http.DefaultClient.Do(req)
	if err != nil {
		return netip.Addr{}
	}
	defer resp.Body.Close()
	body, err := io.ReadAll(io.LimitReader(resp.Body, 64<<10))
	if err != nil {
		return netip.Addr{}
	}
	text := string(body)
	for {
		start := strings.Index(text, "<li>")
		if start < 0 {
			break
		}
		text = text[start+4:]
		end := strings.Index(text, "</li>")
		if end < 0 {
			break
		}
		if addr, err := netip.ParseAddr(strings.TrimSpace(text[:end])); err == nil && isTailscaleIPv4(addr) {
			return addr
		}
		text = text[end+5:]
	}
	return netip.Addr{}
}

func lookupQuad100PTR(ctx context.Context, arpa string) string {
	msg, ok := exchangeQuad100DNS(ctx, arpa, dnsmessage.TypePTR)
	if !ok {
		return ""
	}
	for _, answer := range msg.Answers {
		if ptr, isPTR := answer.Body.(*dnsmessage.PTRResource); isPTR {
			return ptr.PTR.String()
		}
	}
	return ""
}

func lookupQuad100A(ctx context.Context, fqdn string) (netip.Addr, bool) {
	msg, ok := exchangeQuad100DNS(ctx, fqdn+".", dnsmessage.TypeA)
	if !ok {
		return netip.Addr{}, false
	}
	for _, answer := range msg.Answers {
		if a, isA := answer.Body.(*dnsmessage.AResource); isA {
			addr := netip.AddrFrom4(a.A)
			if isTailscaleIPv4(addr) {
				return addr, true
			}
		}
	}
	return netip.Addr{}, false
}

func exchangeQuad100DNS(ctx context.Context, qname string, qtype dnsmessage.Type) (dnsmessage.Message, bool) {
	name, err := dnsmessage.NewName(qname)
	if err != nil {
		return dnsmessage.Message{}, false
	}
	id := uint16(rand.Uint32())
	builder := dnsmessage.NewBuilder(nil, dnsmessage.Header{ID: id, RecursionDesired: true})
	builder.EnableCompression()
	if builder.StartQuestions() != nil || builder.Question(dnsmessage.Question{
		Name:  name,
		Type:  qtype,
		Class: dnsmessage.ClassINET,
	}) != nil {
		return dnsmessage.Message{}, false
	}
	packet, err := builder.Finish()
	if err != nil {
		return dnsmessage.Message{}, false
	}
	dnsCtx, cancel := context.WithTimeout(ctx, quad100Timeout)
	defer cancel()
	conn, err := new(net.Dialer).DialContext(dnsCtx, "udp", quad100DNS)
	if err != nil {
		return dnsmessage.Message{}, false
	}
	defer conn.Close()
	deadline, _ := dnsCtx.Deadline()
	_ = conn.SetDeadline(deadline)
	if _, err := conn.Write(packet); err != nil {
		return dnsmessage.Message{}, false
	}
	var reply [1500]byte
	n, err := conn.Read(reply[:])
	if err != nil {
		return dnsmessage.Message{}, false
	}
	var parsed dnsmessage.Message
	if parsed.Unpack(reply[:n]) != nil || parsed.ID != id || !parsed.Authoritative || parsed.RCode != dnsmessage.RCodeSuccess {
		return dnsmessage.Message{}, false
	}
	return parsed, true
}

func sanitizeTailscaleHostname(value string) string {
	const maxLabelLength = 63
	var builder strings.Builder
	hyphenPending := false
	for _, r := range strings.ToLower(value) {
		switch {
		case (r >= 'a' && r <= 'z') || (r >= '0' && r <= '9'):
			if hyphenPending && builder.Len() > 0 {
				if builder.Len()+2 > maxLabelLength {
					return builder.String()
				}
				builder.WriteByte('-')
			}
			hyphenPending = false
			builder.WriteRune(r)
			if builder.Len() >= maxLabelLength {
				return builder.String()
			}
		case r == '-' || r == ' ' || r == '_' || r == '.':
			hyphenPending = true
		}
	}
	return builder.String()
}

func normalizeHost(host string) string {
	return strings.TrimSuffix(strings.ToLower(strings.Trim(strings.TrimSpace(host), "[]")), ".")
}

func isTailscaleDomain(host string) bool {
	normalized := normalizeHost(host)
	return strings.HasSuffix(normalized, ".ts.net") || strings.HasSuffix(normalized, ".tailscale.net")
}

func resolveDialHost(ctx context.Context, host string) string {
	if !isTailscaleDomain(host) {
		return host
	}
	lookupCtx, cancel := context.WithTimeout(ctx, quad100Timeout)
	defer cancel()
	if addrs, err := net.DefaultResolver.LookupHost(lookupCtx, host); err == nil && len(addrs) > 0 {
		return host
	}
	if addr, ok := lookupQuad100A(ctx, normalizeHost(host)); ok {
		return addr.String()
	}
	return host
}
