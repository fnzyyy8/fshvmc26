<?php
// Dibuat VM Control. Dibaca PHP sebelum skrip apa pun, dan hanya bekerja saat container menyala.
(static function () {
    $args = $_SERVER['argv'] ?? [];
    $tool = basename($args[0] ?? '');
    $on = explode(',', (string) getenv('VMCONTROL_LEWATI'));
    if (PHP_SAPI !== 'cli' || !in_array($tool, ['artisan', 'composer', 'composer.phar'], true)) {
        return;
    }
    $words = array_values(array_filter(array_slice($args, 1), static fn ($a) => $a === '' || $a[0] !== '-'));
    $migrate = $tool === 'artisan' && in_array('migrasi', $on, true) && preg_match('/^(migrate(:(?!status$).+)?|db:(seed|wipe))$/', $words[0] ?? '');
    $install = $tool !== 'artisan' && in_array('paket', $on, true) && $words === ['install'] && !getenv('VMCONTROL_DALAM');
    if (!$migrate && !$install) {
        return;
    }
    // Proses dari "docker exec" berinduk 0, sedangkan milik skrip start berujung di proses 1.
    $pid = getmypid();
    if ($pid === 1 && $install) {
        return;
    }
    while ($pid > 1) {
        $status = @file_get_contents("/proc/$pid/status");
        $pid = $status !== false && preg_match('/^PPid:\s+(\d+)/m', $status, $m) ? (int) $m[1] : 0;
    }
    if ($pid !== 1) {
        return;
    }
    if ($migrate) {
        echo "VM Control: \"php artisan {$words[0]}\" saat container menyala dilewati. Jalankan sendiri jika perlu.", PHP_EOL;
        exit(0);
    }

    // Yang tidak pasti aman dilewati dibiarkan berjalan seperti biasa.
    $json = @file_get_contents('composer.json');
    $lock = @file_get_contents('composer.lock');
    $root = json_decode((string) $json, true);
    if ($lock === false || !is_array($root) || !function_exists('proc_open') || getenv('COMPOSER') || getenv('COMPOSER_VENDOR_DIR') || isset($root['config']['vendor-dir'])
        || !empty($root['config']['classmap-authoritative']) || isset($root['autoload']['classmap']) || isset($root['autoload-dev']['classmap'])
        || isset($root['scripts']['pre-install-cmd']) || isset($root['scripts']['post-install-cmd']) || preg_grep('/^(-d|--working-dir|--dry-run|-h|--help)/', $args)
        || strpos($lock, '"type": "path"') !== false) {
        return;
    }
    $state = static fn () => is_file('vendor/autoload.php') ? (string) @hash_file('sha256', 'vendor/composer/installed.json') : '';
    $wanted = hash('sha256', serialize([$json, $lock, PHP_VERSION, get_loaded_extensions(), array_slice($args, 1), getenv('COMPOSER_NO_DEV')]));
    $mark = 'vendor/.vmcontrol';
    if ($state() !== '' && @file_get_contents($mark) === $wanted . ' ' . $state()) {
        echo 'VM Control: composer install dilewati, daftar paketnya tidak berubah.', PHP_EOL;
        exit(0);
    }
    $command = explode("\0", rtrim((string) @file_get_contents('/proc/self/cmdline'), "\0"));
    if (count($command) < 2) {
        return;
    }
    $command[0] = PHP_BINARY;
    @unlink($mark);
    $run = proc_open($command, [STDIN, STDOUT, STDERR], $pipes, null, ['VMCONTROL_DALAM' => '1'] + getenv());
    if ($run === false) {
        return;
    }
    $code = proc_close($run);
    if ($code === 0 && $state() !== '') {
        @file_put_contents($mark, $wanted . ' ' . $state());
    }
    exit($code < 0 ? 1 : $code);
})();
