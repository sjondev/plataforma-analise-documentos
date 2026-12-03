# AWS: a mesma arquitetura da Azure. Uma máquina EC2 com Docker rodando a stack do servidor VPS, volume de dados
# separado, IP fixo (Elastic IP), firewall (80/443 para todos, 22 só para admin_cidr) e um bucket S3 para os backups.
terraform {
  required_version = ">= 1.6"
  required_providers {
    aws = { source = "hashicorp/aws", version = "~> 5.80" }
  }
}

provider "aws" {
  region = var.aws_regiao
  default_tags {
    tags = { projeto = var.nome, ambiente = var.ambiente, gerenciado_por = "terraform" }
  }
}

locals {
  prefixo = "${var.nome}-${var.ambiente}"
  tamanhos = {
    pequeno = "m6i.large"
    medio   = "m6i.xlarge"
    grande  = "m6i.2xlarge"
  }
}

data "aws_availability_zones" "zonas" {
  state = "available"
}

data "aws_ami" "ubuntu" {
  most_recent = true
  owners      = ["099720109477"] # Canonical
  filter {
    name   = "name"
    values = ["ubuntu/images/hvm-ssd-gp3/ubuntu-noble-24.04-amd64-server-*"]
  }
}

resource "aws_vpc" "rede" {
  cidr_block           = "10.30.0.0/16"
  enable_dns_hostnames = true
  tags                 = { Name = "vpc-${local.prefixo}" }
}

resource "aws_internet_gateway" "saida" {
  vpc_id = aws_vpc.rede.id
}

resource "aws_subnet" "app" {
  vpc_id            = aws_vpc.rede.id
  cidr_block        = "10.30.1.0/24"
  availability_zone = data.aws_availability_zones.zonas.names[0]
  tags              = { Name = "snet-${local.prefixo}" }
}

resource "aws_route_table" "publica" {
  vpc_id = aws_vpc.rede.id
  route {
    cidr_block = "0.0.0.0/0"
    gateway_id = aws_internet_gateway.saida.id
  }
}

resource "aws_route_table_association" "app" {
  subnet_id      = aws_subnet.app.id
  route_table_id = aws_route_table.publica.id
}

resource "aws_security_group" "firewall" {
  name   = "sg-${local.prefixo}"
  vpc_id = aws_vpc.rede.id

  ingress {
    description = "SSH do administrador"
    from_port   = 22
    to_port     = 22
    protocol    = "tcp"
    cidr_blocks = [var.admin_cidr]
  }
  ingress {
    description = "HTTP (redireciona para HTTPS)"
    from_port   = 80
    to_port     = 80
    protocol    = "tcp"
    cidr_blocks = ["0.0.0.0/0"]
  }
  ingress {
    description = "HTTPS"
    from_port   = 443
    to_port     = 443
    protocol    = "tcp"
    cidr_blocks = ["0.0.0.0/0"]
  }
  ingress {
    description = "HTTP/3"
    from_port   = 443
    to_port     = 443
    protocol    = "udp"
    cidr_blocks = ["0.0.0.0/0"]
  }
  egress {
    from_port   = 0
    to_port     = 0
    protocol    = "-1"
    cidr_blocks = ["0.0.0.0/0"]
  }
}

resource "aws_key_pair" "admin" {
  key_name   = "key-${local.prefixo}"
  public_key = var.ssh_public_key
}

# Permissão da máquina para gravar no bucket de backups, sem chave de acesso guardada nela.
resource "aws_iam_role" "vm" {
  name = "role-${local.prefixo}"
  assume_role_policy = jsonencode({
    Version   = "2012-10-17"
    Statement = [{ Effect = "Allow", Principal = { Service = "ec2.amazonaws.com" }, Action = "sts:AssumeRole" }]
  })
}

resource "aws_iam_role_policy" "backups" {
  name = "backups"
  role = aws_iam_role.vm.id
  policy = jsonencode({
    Version = "2012-10-17"
    Statement = [{
      Effect   = "Allow"
      Action   = ["s3:PutObject", "s3:GetObject", "s3:ListBucket"]
      Resource = [aws_s3_bucket.backups.arn, "${aws_s3_bucket.backups.arn}/*"]
    }]
  })
}

resource "aws_iam_instance_profile" "vm" {
  name = "profile-${local.prefixo}"
  role = aws_iam_role.vm.name
}

resource "aws_instance" "vm" {
  ami                    = data.aws_ami.ubuntu.id
  instance_type          = local.tamanhos[var.tamanho]
  subnet_id              = aws_subnet.app.id
  vpc_security_group_ids = [aws_security_group.firewall.id]
  key_name               = aws_key_pair.admin.key_name
  iam_instance_profile   = aws_iam_instance_profile.vm.name
  tags                   = { Name = "vm-${local.prefixo}" }

  metadata_options {
    http_tokens = "required" # IMDSv2
  }

  root_block_device {
    volume_type = "gp3"
    volume_size = 64
    encrypted   = true
  }

  user_data = templatefile("${path.module}/../comum/cloud-init.yaml.tftpl", {
    ssh_public_key = var.ssh_public_key
    disco_dados    = "/dev/nvme1n1"
    repositorio    = var.repositorio
  })
}

resource "aws_ebs_volume" "dados" {
  availability_zone = data.aws_availability_zones.zonas.names[0]
  size              = var.disco_dados_gb
  type              = "gp3"
  encrypted         = true
  tags              = { Name = "disk-${local.prefixo}-dados" }

  lifecycle {
    prevent_destroy = true # os dados da plataforma ficam aqui
  }
}

resource "aws_volume_attachment" "dados" {
  device_name = "/dev/sdf"
  volume_id   = aws_ebs_volume.dados.id
  instance_id = aws_instance.vm.id
}

resource "aws_eip" "ip" {
  instance = aws_instance.vm.id
  domain   = "vpc"
}

# Cópia externa dos backups: versionamento, criptografia, sem acesso público e versões antigas apagadas em 30 dias.
resource "aws_s3_bucket" "backups" {
  bucket_prefix = "${local.prefixo}-backups-"
}

resource "aws_s3_bucket_versioning" "backups" {
  bucket = aws_s3_bucket.backups.id
  versioning_configuration {
    status = "Enabled"
  }
}

resource "aws_s3_bucket_server_side_encryption_configuration" "backups" {
  bucket = aws_s3_bucket.backups.id
  rule {
    apply_server_side_encryption_by_default {
      sse_algorithm = "AES256"
    }
  }
}

resource "aws_s3_bucket_public_access_block" "backups" {
  bucket                  = aws_s3_bucket.backups.id
  block_public_acls       = true
  block_public_policy     = true
  ignore_public_acls      = true
  restrict_public_buckets = true
}

resource "aws_s3_bucket_lifecycle_configuration" "backups" {
  bucket = aws_s3_bucket.backups.id
  rule {
    id     = "versoes-antigas"
    status = "Enabled"
    filter {}
    noncurrent_version_expiration {
      noncurrent_days = 30
    }
  }
}
