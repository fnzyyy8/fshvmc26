<?php
// Dibuat VM Control. Melewati migrasi yang dijalankan saat container menyala.
(static function () {
    $args = $_SERVER['argv'] ?? [];
    if (PHP_SAPI !== 'cli' || basename($args[0] ?? '') !== 'artisan') {
        return;
    }
    $command = current(array_filter(array_slice($args, 1), static fn ($a) => $a === '' || $a[0] !== '-'));
    if (!preg_match('/^migrate(:(?!status$).+)?$/', (string) $command)) {
        return;
    }
    // Proses dari "docker exec" berinduk 0, sedangkan milik skrip start berujung di proses 1.
    $pid = getmypid();
    if ($pid === 1) {
        return;
    }
    while ($pid > 1) {
        $status = @file_get_contents("/proc/$pid/status");
        $pid = $status !== false && preg_match('/^PPid:\s+(\d+)/m', $status, $m) ? (int) $m[1] : 0;
    }
    if ($pid === 1) {
        echo 'VM Control: migrasi saat container menyala dilewati. Jalankan sendiri lewat docker compose exec.', PHP_EOL;
        exit(0);
    }
})();

