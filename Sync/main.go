package main

import (
	"archive/zip"
	"bytes"
	"crypto/ecdsa"
	"crypto/elliptic"
	"crypto/rand"
	"crypto/sha256"
	"crypto/subtle"
	"crypto/tls"
	"crypto/x509"
	"crypto/x509/pkix"
	"encoding/hex"
	"encoding/json"
	"encoding/pem"
	"errors"
	"flag"
	"fmt"
	"io"
	"log"
	"math/big"
	"net"
	"net/http"
	"os"
	"os/exec"
	"path/filepath"
	"runtime"
	"sort"
	"strings"
	"sync"
	"time"
	"unicode"
)

const limit = 80 * 1024 * 1024
const unpacked = 256 * 1024 * 1024

type identity struct {
	Token string
	Cert  []byte
	Key   []byte
}
type painting struct {
	File     string    `json:"file"`
	Title    string    `json:"title"`
	Revision string    `json:"revision"`
	Updated  time.Time `json:"updated"`
}
type service struct {
	directory string
	token     string
	mu        sync.Mutex
	indexMu   sync.Mutex
	index     map[string]indexEntry
}
type indexEntry struct {
	info os.FileInfo
	item painting
}

func atomic(file string, data []byte) error {
	f, err := os.CreateTemp(filepath.Dir(file), ".raint-sync-*")
	if err != nil {
		return err
	}
	defer os.Remove(f.Name())
	_, err = f.Write(data)
	if err == nil {
		err = f.Sync()
	}
	done := f.Close()
	if err != nil {
		return err
	}
	if done != nil {
		return done
	}
	return os.Rename(f.Name(), file)
}

func loadIdentity(file string) (identity, error) {
	var item identity
	b, err := os.ReadFile(file)
	if err == nil {
		err = json.Unmarshal(b, &item)
		if err == nil && len(item.Token) != 64 {
			err = fmt.Errorf("invalid pairing token")
		}
		return item, err
	}
	if !errors.Is(err, os.ErrNotExist) {
		return item, err
	}
	key, err := ecdsa.GenerateKey(elliptic.P256(), rand.Reader)
	if err != nil {
		return item, err
	}
	k, err := x509.MarshalPKCS8PrivateKey(key)
	if err != nil {
		return item, err
	}
	serial, err := rand.Int(rand.Reader, new(big.Int).Lsh(big.NewInt(1), 128))
	if err != nil {
		return item, err
	}
	now := time.Now()
	t := x509.Certificate{SerialNumber: serial, Subject: pkix.Name{CommonName: "Raint Phone Sync"}, NotBefore: now.Add(-time.Hour), NotAfter: now.AddDate(10, 0, 0), KeyUsage: x509.KeyUsageDigitalSignature, ExtKeyUsage: []x509.ExtKeyUsage{x509.ExtKeyUsageServerAuth}}
	cert, err := x509.CreateCertificate(rand.Reader, &t, &t, &key.PublicKey, key)
	if err != nil {
		return item, err
	}
	token := make([]byte, 32)
	if _, err = rand.Read(token); err != nil {
		return item, err
	}
	item = identity{hex.EncodeToString(token), pem.EncodeToMemory(&pem.Block{Type: "CERTIFICATE", Bytes: cert}), pem.EncodeToMemory(&pem.Block{Type: "PRIVATE KEY", Bytes: k})}
	b, err = json.Marshal(item)
	if err != nil {
		return item, err
	}
	return item, atomic(file, b)
}

func validName(s string) bool {
	ext := strings.ToLower(filepath.Ext(s))
	if len(s) > 180 || len(s) <= len(ext) || (ext != ".raint" && ext != ".raintanim") || filepath.Base(s) != s || strings.HasPrefix(s, ".") || strings.ContainsAny(s, "/\\<>:\"|?*") {
		return false
	}
	for _, r := range s {
		if unicode.IsControl(r) {
			return false
		}
	}
	stem := strings.ToUpper(strings.TrimRight(strings.SplitN(s, ".", 2)[0], " "))
	if stem == "CON" || stem == "NUL" || stem == "AUX" || stem == "PRN" {
		return false
	}
	return len(stem) != 4 || (!strings.HasPrefix(stem, "COM") && !strings.HasPrefix(stem, "LPT")) || stem[3] < '0' || stem[3] > '9'
}

func titleOf(raw []byte, filename string) (string, error) {
	z, err := zip.NewReader(bytes.NewReader(raw), int64(len(raw)))
	if err != nil {
		return "", err
	}
	if len(z.File) < 1 || len(z.File) > 4096 {
		return "", fmt.Errorf("archive size")
	}
	var total uint64
	entries := make(map[string]*zip.File, len(z.File))
	for _, f := range z.File {
		if f.UncompressedSize64 > unpacked || total > unpacked-f.UncompressedSize64 || entries[f.Name] != nil {
			return "", fmt.Errorf("invalid archive entry")
		}
		total += f.UncompressedSize64
		entries[f.Name] = f
	}
	if strings.EqualFold(filepath.Ext(filename), ".raintanim") {
		var animation struct {
			Title                string
			Version, Fps, Active int
			Frames               []struct {
				Id       string
				Exposure int
			}
		}
		if err := readManifest(entries["animation.json"], 128000, &animation); err != nil || animation.Version != 1 ||
			animation.Fps < 1 || animation.Fps > 60 || len(animation.Frames) < 1 || len(animation.Frames) > 120 || animation.Active < 0 || animation.Active >= len(animation.Frames) {
			return "", fmt.Errorf("unsupported animation")
		}
		width, height := 0, 0
		ids := make(map[string]bool, len(animation.Frames))
		for i, frame := range animation.Frames {
			id := strings.ToLower(frame.Id)
			decoded, badID := hex.DecodeString(strings.ReplaceAll(id, "-", ""))
			if len(id) != 36 || len(decoded) != 16 || badID != nil || id[8] != '-' || id[13] != '-' || id[18] != '-' || id[23] != '-' ||
				id == "00000000-0000-0000-0000-000000000000" || ids[id] || frame.Exposure < 1 || frame.Exposure > 120 {
				return "", fmt.Errorf("invalid animation frame")
			}
			ids[id] = true
			manifest, err := readPaintingManifest(entries[fmt.Sprintf("frames/%03d/manifest.json", i)])
			if err != nil || (i > 0 && (width != manifest.Width || height != manifest.Height)) {
				return "", fmt.Errorf("invalid animation frame painting")
			}
			width, height = manifest.Width, manifest.Height
		}
		return animation.Title, nil
	}
	m, err := readPaintingManifest(entries["manifest.json"])
	return m.Title, err
}

func readManifest(entry *zip.File, max int64, output any) error {
	if entry == nil || entry.UncompressedSize64 > uint64(max) {
		return fmt.Errorf("missing project manifest")
	}
	input, err := entry.Open()
	if err != nil {
		return err
	}
	defer input.Close()
	data, err := io.ReadAll(io.LimitReader(input, max+1))
	if err != nil || int64(len(data)) > max {
		return fmt.Errorf("invalid project manifest")
	}
	return json.Unmarshal(data, output)
}

type paintingManifest struct {
	Format, Title          string
	Version, Width, Height int
	Layers                 []json.RawMessage
}

func readPaintingManifest(entry *zip.File) (paintingManifest, error) {
	var m paintingManifest
	if err := readManifest(entry, 2000000, &m); err != nil || m.Format != "raint" || m.Version != 1 || m.Width < 1 || m.Width > 8192 || m.Height < 1 || m.Height > 8192 || len(m.Layers) < 1 || len(m.Layers) > 512 {
		return m, fmt.Errorf("unsupported painting")
	}
	return m, nil
}

func revision(b []byte) string { return fmt.Sprintf("%x", sha256.Sum256(b)) }

func current(file string) ([]byte, os.FileInfo, error) {
	stat, err := os.Lstat(file)
	if err != nil {
		return nil, nil, err
	}
	if !stat.Mode().IsRegular() || stat.Size() > limit {
		return nil, nil, fmt.Errorf("unavailable painting")
	}
	f, err := os.Open(file)
	if err != nil {
		return nil, nil, err
	}
	defer f.Close()
	stat, err = f.Stat()
	if err != nil {
		return nil, nil, err
	}
	data, err := io.ReadAll(io.LimitReader(f, limit+1))
	if len(data) > limit {
		return nil, nil, fmt.Errorf("painting exceeds the sync limit")
	}
	return data, stat, err
}

func describe(data []byte, stat os.FileInfo) (painting, error) {
	name, err := titleOf(data, stat.Name())
	if name == "" {
		name = strings.TrimSuffix(stat.Name(), filepath.Ext(stat.Name()))
	}
	return painting{stat.Name(), name, revision(data), stat.ModTime().UTC()}, err
}

func (s *service) metadata(file string) (painting, error) {
	info, err := os.Lstat(file)
	if err != nil {
		return painting{}, err
	}
	if !info.Mode().IsRegular() || info.Size() > limit {
		return painting{}, fmt.Errorf("unavailable project")
	}
	s.indexMu.Lock()
	cached, ok := s.index[file]
	s.indexMu.Unlock()
	if ok && info.Size() == cached.info.Size() && info.ModTime().Equal(cached.info.ModTime()) && os.SameFile(info, cached.info) {
		return cached.item, nil
	}
	data, stat, err := current(file)
	if err != nil {
		return painting{}, err
	}
	item, err := describe(data, stat)
	if err != nil {
		return painting{}, err
	}
	s.indexMu.Lock()
	if s.index == nil || len(s.index) >= 2048 {
		s.index = make(map[string]indexEntry)
	}
	s.index[file] = indexEntry{stat, item}
	s.indexMu.Unlock()
	return item, nil
}

func jsonWrite(w http.ResponseWriter, v any) {
	w.Header().Set("Content-Type", "application/json")
	_ = json.NewEncoder(w).Encode(v)
}

func (s *service) list(w http.ResponseWriter) {
	items := []painting{}
	files, err := os.ReadDir(s.directory)
	if err != nil {
		http.Error(w, "Gallery unavailable.", 500)
		return
	}
	for _, file := range files {
		if !file.Type().IsRegular() || !validName(file.Name()) {
			continue
		}
		if p, err := s.metadata(filepath.Join(s.directory, file.Name())); err == nil {
			items = append(items, p)
		}
	}
	sort.Slice(items, func(i, j int) bool { return items[i].Updated.After(items[j].Updated) })
	jsonWrite(w, items)
}

func (s *service) wasRemoved(name string) bool {
	entries, err := os.ReadDir(filepath.Join(s.directory, ".trash", name))
	return err == nil && len(entries) != 0
}

func (s *service) ServeHTTP(w http.ResponseWriter, r *http.Request) {
	w.Header().Set("Cache-Control", "no-store")
	if subtle.ConstantTimeCompare([]byte(r.Header.Get("Authorization")), []byte("Bearer "+s.token)) != 1 {
		http.Error(w, "Invalid pairing code.", 401)
		return
	}
	w.Header().Set("X-Raint-Sync", "2")
	if r.URL.Path == "/v1/projects" && r.Method == http.MethodGet {
		s.list(w)
		return
	}
	name := r.URL.Query().Get("file")
	if r.URL.Path != "/v1/project" || !validName(name) {
		http.NotFound(w, r)
		return
	}
	file := filepath.Join(s.directory, name)
	if r.Method == http.MethodHead {
		item, err := s.metadata(file)
		if err != nil {
			if errors.Is(err, os.ErrNotExist) && s.wasRemoved(name) {
				w.WriteHeader(http.StatusGone)
				return
			}
			http.NotFound(w, r)
			return
		}
		w.Header().Set("X-Raint-Revision", item.Revision)
		if r.Header.Get("X-Raint-Revision") == item.Revision {
			w.WriteHeader(http.StatusNotModified)
			return
		}
		w.WriteHeader(http.StatusOK)
		return
	}
	if r.Method == http.MethodGet {
		data, stat, err := current(file)
		if err != nil {
			if errors.Is(err, os.ErrNotExist) && s.wasRemoved(name) {
				http.Error(w, "The painting was removed from the PC gallery.", http.StatusGone)
				return
			}
			http.NotFound(w, r)
			return
		}
		item, err := describe(data, stat)
		if err != nil {
			http.Error(w, "Invalid painting.", 422)
			return
		}
		w.Header().Set("X-Raint-Revision", item.Revision)
		if r.Header.Get("X-Raint-Revision") == item.Revision {
			w.WriteHeader(http.StatusNotModified)
			return
		}
		w.Header().Set("Content-Type", "application/octet-stream")
		_, _ = w.Write(data)
		return
	}
	if r.Method == http.MethodDelete {
		s.removePainting(w, file, name, r.Header.Get("X-Raint-Revision"))
		return
	}
	if r.Method != http.MethodPut {
		w.WriteHeader(405)
		return
	}
	beforeRev := r.Header.Get("X-Raint-Revision")
	if beforeRev != "" {
		if _, err := hex.DecodeString(beforeRev); err != nil || len(beforeRev) != 64 {
			http.Error(w, "Invalid revision.", 400)
			return
		}
	}
	data, err := io.ReadAll(http.MaxBytesReader(w, r.Body, limit))
	if err != nil {
		http.Error(w, "Painting upload interrupted or too large.", 413)
		return
	}
	title, err := titleOf(data, name)
	if err != nil {
		http.Error(w, "Unsupported painting.", 422)
		return
	}
	want := revision(data)
	s.mu.Lock()
	defer s.mu.Unlock()
	release, err := lockGallery(s.directory)
	if err != nil {
		http.Error(w, "The PC is saving a painting. Try again in a moment.", 503)
		return
	}
	defer release()
	before, stat, err := current(file)
	exists := err == nil
	if errors.Is(err, os.ErrNotExist) && (beforeRev != "" || s.wasRemoved(name)) {
		http.Error(w, "The painting was removed from the PC gallery.", http.StatusGone)
		return
	}
	if (!exists && !errors.Is(err, os.ErrNotExist)) || (exists && revision(before) != beforeRev && revision(before) != want) {
		http.Error(w, "The painting changed on the PC.", 409)
		return
	}
	if !exists || revision(before) != want {
		if stat != nil {
			dir := filepath.Join(s.directory, ".history")
			if err = os.MkdirAll(dir, 0700); err == nil {
				old := filepath.Join(dir, revision(before)+filepath.Ext(name))
				if _, err = os.Stat(old); errors.Is(err, os.ErrNotExist) {
					err = atomic(old, before)
				}
			}
			if err != nil {
				http.Error(w, "Could not preserve the previous save.", 500)
				return
			}
		}
		if err = atomic(file, data); err != nil {
			http.Error(w, "Could not save the painting.", 500)
			return
		}
	}
	jsonWrite(w, painting{name, title, want, time.Now().UTC()})
}

func (s *service) removePainting(w http.ResponseWriter, file, name, expected string) {
	if _, err := hex.DecodeString(expected); err != nil || len(expected) != 64 {
		http.Error(w, "A valid painting revision is required.", http.StatusBadRequest)
		return
	}
	s.mu.Lock()
	defer s.mu.Unlock()
	release, err := lockGallery(s.directory)
	if err != nil {
		http.Error(w, "The PC is saving a painting. Try again in a moment.", http.StatusServiceUnavailable)
		return
	}
	defer release()
	data, _, err := current(file)
	if errors.Is(err, os.ErrNotExist) {
		w.WriteHeader(http.StatusNoContent)
		return
	}
	if err != nil {
		http.Error(w, "Could not read the painting.", http.StatusInternalServerError)
		return
	}
	if revision(data) != expected {
		http.Error(w, "The painting changed on the PC.", http.StatusConflict)
		return
	}
	trash := filepath.Join(s.directory, ".trash", name)
	if err = os.MkdirAll(trash, 0700); err == nil {
		err = os.Rename(file, filepath.Join(trash, fmt.Sprintf("%d%s", time.Now().UnixNano(), filepath.Ext(name))))
	}
	if err != nil {
		http.Error(w, "Could not move the painting to the trash.", http.StatusInternalServerError)
		return
	}
	w.WriteHeader(http.StatusNoContent)
}

func addresses() []string {
	var matches []string
	nics, _ := net.Interfaces()
	for _, nic := range nics {
		if nic.Flags&net.FlagUp == 0 || nic.Flags&net.FlagLoopback != 0 {
			continue
		}
		all, _ := nic.Addrs()
		for _, a := range all {
			ip, _, err := net.ParseCIDR(a.String())
			if err == nil && ip.To4() != nil && !ip.IsLinkLocalUnicast() {
				matches = append(matches, ip.String())
			}
		}
	}
	return matches
}

func main() {
	config, err := os.UserConfigDir()
	if err != nil {
		log.Fatal(err)
	}
	state := flag.String("state", filepath.Join(config, "Raint", "Phone Sync"), "private settings folder")
	gallery := flag.String("gallery", "", "synced paintings folder")
	listen := flag.String("listen", "0.0.0.0:41718", "listen address")
	pairFile := flag.String("pair-file", "", "write test-only loopback pairing to a file")
	flag.Parse()
	if *gallery == "" {
		*gallery = filepath.Join(*state, "Paintings")
	}
	if err = os.MkdirAll(*gallery, 0700); err != nil {
		log.Fatal(err)
	}
	if err = os.MkdirAll(*state, 0700); err != nil {
		log.Fatal(err)
	}
	id, err := loadIdentity(filepath.Join(*state, "pairing.json"))
	if err != nil {
		log.Fatal(err)
	}
	cert, err := tls.X509KeyPair(id.Cert, id.Key)
	if err != nil {
		log.Fatal(err)
	}
	pin := fmt.Sprintf("%x", sha256.Sum256(cert.Certificate[0]))
	listener, err := net.Listen("tcp4", *listen)
	if err != nil {
		log.Fatal(err)
	}
	port := listener.Addr().(*net.TCPAddr).Port
	code := func(ip string) string { return fmt.Sprintf("raint1|%s|%d|%s|%s", ip, port, pin, id.Token) }
	if *pairFile != "" {
		if err = atomic(*pairFile, []byte(code("127.0.0.1"))); err != nil {
			log.Fatal(err)
		}
	} else {
		fmt.Println("Raint Phone Sync")
		fmt.Println("\nPaintings folder:", *gallery)
		fmt.Println("Keep this window open. Paste a pairing code into Phone sync on Android.")
		ips := addresses()
		for _, ip := range ips {
			fmt.Println("\n" + code(ip))
		}
		if runtime.GOOS == "windows" {
			if len(ips) > 0 {
				clip := exec.Command("clip.exe")
				clip.Stdin = strings.NewReader(code(ips[0]))
				if clip.Run() == nil {
					fmt.Println("\nThe first code was copied to the clipboard.")
				}
			}
			_ = exec.Command("explorer.exe", *gallery).Start()
		}
	}
	h := &http.Server{Handler: &service{directory: *gallery, token: id.Token}, ReadHeaderTimeout: 5 * time.Second, ReadTimeout: 45 * time.Second, WriteTimeout: 60 * time.Second, MaxHeaderBytes: 8192, TLSConfig: &tls.Config{MinVersion: tls.VersionTLS12, Certificates: []tls.Certificate{cert}}}
	log.Fatal(h.ServeTLS(listener, "", ""))
}
