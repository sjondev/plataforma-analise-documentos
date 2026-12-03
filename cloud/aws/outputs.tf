output "ip_publico" { value = aws_eip.ip.public_ip }
output "ssh" { value = "ssh deploy@${aws_eip.ip.public_ip}" }
output "backup_destino" { value = "s3:${aws_s3_bucket.backups.bucket}" }
