<?php
class AuthController
{
    public function login(array $user): void
    {
        $_SESSION['user_id']   = $user['maNguoiDung'];
        $_SESSION['user_role'] = $user['vaiTro'];
    }
}
